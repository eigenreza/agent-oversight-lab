using System.ClientModel;
using System.Net;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;

namespace Oversight.Agents.Providers;

/// <summary>Settings for <see cref="ResilientChatClient"/>. The defaults suit a laptop model server and a free hosted tier.</summary>
public sealed record ProviderResilienceOptions
{
    /// <summary>Retries after the first attempt, each waiting longer than the last with jitter. Zero disables retries.</summary>
    public int MaxRetries { get; init; } = 3;

    /// <summary>Base delay before the first retry; later retries grow exponentially from it.</summary>
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Share of failed calls within the sampling window that opens the circuit.</summary>
    public double FailureRatio { get; init; } = 0.5;

    /// <summary>Calls that must have happened in the window before the ratio is judged.</summary>
    public int MinimumThroughput { get; init; } = 4;

    public TimeSpan SamplingDuration { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How long calls fail at once after the circuit opened, before one trial call is let through.</summary>
    public TimeSpan BreakDuration { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// Wraps a provider chat client in a retry with exponential backoff and jitter and a circuit breaker.
/// Transient failures (network errors, timeouts, 408, per-minute 429 and 5xx answers) are retried; after
/// enough of them in a short window the circuit opens and calls fail immediately with
/// <see cref="BrokenCircuitException"/> until the break passes, so a provider that is down is not hammered
/// and the caller can fall back (the demo falls back to replay). Nothing else is retried: a budget
/// refusal, a refused credential, a 429 that names a day-long window or an invalid request is final.
/// Streaming calls pass through untouched; the lab does not use them.
/// </summary>
public sealed class ResilientChatClient : DelegatingChatClient
{
    private readonly ResiliencePipeline _pipeline;

    public ResilientChatClient(IChatClient innerClient, ProviderResilienceOptions? options = null, ILogger? logger = null)
        : base(innerClient)
    {
        options ??= new ProviderResilienceOptions();
        var builder = new ResiliencePipelineBuilder();
        if (options.MaxRetries > 0)
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome.Exception, args.Context.CancellationToken)),
                MaxRetryAttempts = options.MaxRetries,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = options.BaseDelay,
                DelayGenerator = args => ValueTask.FromResult(RetryAfter(args.Outcome.Exception)),
                OnRetry = args =>
                {
                    logger?.LogWarning("Provider call failed ({Reason}); retry {Attempt} in {Delay:0.0} s.", Describe(args.Outcome.Exception), args.AttemptNumber + 1, args.RetryDelay.TotalSeconds);
                    return default;
                },
            });
        }

        _pipeline = builder
            .AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                ShouldHandle = args => ValueTask.FromResult(IsTransient(args.Outcome.Exception, args.Context.CancellationToken)),
                FailureRatio = options.FailureRatio,
                MinimumThroughput = options.MinimumThroughput,
                SamplingDuration = options.SamplingDuration,
                BreakDuration = options.BreakDuration,
                OnOpened = args =>
                {
                    logger?.LogWarning("Provider circuit opened for {Break:0} s after {Reason}.", args.BreakDuration.TotalSeconds, Describe(args.Outcome.Exception));
                    return default;
                },
                OnClosed = _ =>
                {
                    logger?.LogInformation("Provider circuit closed again.");
                    return default;
                },
            })
            .Build();
    }

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        await _pipeline.ExecuteAsync(
            async token => await InnerClient.GetResponseAsync(messages, options, token).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

    /// <summary>True for failures worth another try: the caller did not cancel, and the cause is network, timeout, throttling or a server error.</summary>
    public static bool IsTransient(Exception? exception, CancellationToken callerToken)
    {
        if (exception is null || callerToken.IsCancellationRequested)
        {
            return false;
        }

        return exception is not BrokenCircuitException && ProviderFailure.Classify(exception) == ProviderFailureKind.Transient;
    }

    /// <summary>The wait a provider asked for in a retry-after header, plus a second, capped at 90 seconds; null leaves the backoff as configured.</summary>
    public static TimeSpan? RetryAfter(Exception? exception)
    {
        if (exception is ClientResultException c
            && c.GetRawResponse() is { } response
            && response.Headers.TryGetValue("retry-after", out string? header)
            && double.TryParse(header, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double seconds)
            && seconds >= 0)
        {
            return TimeSpan.FromSeconds(Math.Min(seconds + 1, 90));
        }

        return null;
    }

    private static string Describe(Exception? exception) => exception switch
    {
        null => "no exception",
        ClientResultException c => $"status {c.Status}",
        _ => exception.GetType().Name,
    };
}
