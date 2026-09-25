using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Oversight.Agents.Providers;

/// <summary>Limits a run stays under so a hosted provider never has to refuse a call. Zero turns a limit off.</summary>
public sealed record ThrottleOptions
{
    public static ThrottleOptions None { get; } = new();

    /// <summary>Minimum time between the starts of two calls, to stay under a requests-per-minute limit.</summary>
    public TimeSpan MinimumInterval { get; init; }

    /// <summary>Estimated tokens allowed to start within one window, to stay under a tokens-per-minute limit.</summary>
    public int TokensPerMinute { get; init; }

    /// <summary>Length of the token window. Providers count per minute; tests use a shorter window.</summary>
    public TimeSpan Window { get; init; } = TimeSpan.FromMinutes(1);

    public bool IsActive => MinimumInterval > TimeSpan.Zero || TokensPerMinute > 0;
}

/// <summary>
/// Keeps a run under a provider's per-minute limits: a minimum interval between the starts of consecutive
/// calls, and a ceiling on the tokens that may start within a sliding window. Tokens are estimated before
/// the call from the prompt length and the output cap, then corrected to the provider's own count when the
/// answer arrives, so the window reflects real usage as closely as the provider reports it. One instance
/// must be shared by every call that counts against the same limit. Inactive options pass calls through.
/// </summary>
public sealed class ThrottlingChatClient(IChatClient innerClient, ThrottleOptions options, TimeProvider? timeProvider = null) : DelegatingChatClient(innerClient)
{
    private const int CharactersPerToken = 4;

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<Reservation> _window = [];
    private DateTimeOffset _nextAllowedStart = DateTimeOffset.MinValue;

    public ThrottlingChatClient(IChatClient innerClient, TimeSpan minimumInterval)
        : this(innerClient, new ThrottleOptions { MinimumInterval = minimumInterval })
    {
    }

    public ThrottleOptions Options { get; } = options ?? throw new ArgumentNullException(nameof(options));

    /// <summary>A rough token count for a request: prompt text at four characters per token plus the output cap.</summary>
    public static long Estimate(IEnumerable<ChatMessage> messages, ChatOptions? chatOptions)
    {
        ArgumentNullException.ThrowIfNull(messages);
        long characters = 0;
        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                characters += content switch
                {
                    TextContent text => text.Text.Length,
                    FunctionCallContent call => call.Name.Length + (call.Arguments?.Sum(a => a.Key.Length + (a.Value?.ToString()?.Length ?? 0)) ?? 0),
                    FunctionResultContent result => result.Result?.ToString()?.Length ?? 0,
                    _ => 0,
                };
            }
        }

        return characters / CharactersPerToken + (chatOptions?.MaxOutputTokens ?? 0);
    }

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Reservation? reservation = await WaitForSlotAsync(Estimate(list, options), cancellationToken).ConfigureAwait(false);
        ChatResponse response = await base.GetResponseAsync(list, options, cancellationToken).ConfigureAwait(false);
        Correct(reservation, response.Usage);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var list = messages.ToList();
        Reservation? reservation = await WaitForSlotAsync(Estimate(list, options), cancellationToken).ConfigureAwait(false);
        UsageDetails? usage = null;
        await foreach (ChatResponseUpdate update in base.GetStreamingResponseAsync(list, options, cancellationToken).ConfigureAwait(false))
        {
            usage = update.Contents.OfType<UsageContent>().Select(u => u.Details).LastOrDefault() ?? usage;
            yield return update;
        }

        Correct(reservation, usage);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gate.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task<Reservation?> WaitForSlotAsync(long estimatedTokens, CancellationToken cancellationToken)
    {
        if (!Options.IsActive)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            while (true)
            {
                DateTimeOffset now = _time.GetUtcNow();
                _window.RemoveAll(r => r.At + Options.Window <= now);

                DateTimeOffset earliest = _nextAllowedStart;
                if (Options.TokensPerMinute > 0 && _window.Count > 0 && _window.Sum(r => r.Tokens) + estimatedTokens > Options.TokensPerMinute)
                {
                    // Wait for the oldest reservation to leave the window; a request larger than the whole
                    // window goes through alone, because waiting would never make it fit.
                    DateTimeOffset oldestLeaves = _window.Min(r => r.At) + Options.Window;
                    earliest = oldestLeaves > earliest ? oldestLeaves : earliest;
                }

                TimeSpan wait = earliest - now;
                if (wait <= TimeSpan.Zero)
                {
                    var reservation = new Reservation(now, estimatedTokens);
                    _window.Add(reservation);
                    _nextAllowedStart = now + Options.MinimumInterval;
                    return reservation;
                }

                await Task.Delay(wait, _time, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Correct(Reservation? reservation, UsageDetails? usage)
    {
        if (reservation is null || usage?.TotalTokenCount is not long total || total <= 0)
        {
            return;
        }

        lock (_window)
        {
            reservation.Tokens = total;
        }
    }

    private sealed class Reservation(DateTimeOffset at, long tokens)
    {
        public DateTimeOffset At { get; } = at;

        public long Tokens { get; set; } = tokens;
    }
}
