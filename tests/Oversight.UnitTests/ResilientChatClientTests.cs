using Microsoft.Extensions.AI;
using Oversight.Agents.Providers;
using Polly.CircuitBreaker;

namespace Oversight.UnitTests;

public sealed class ResilientChatClientTests
{
    private static readonly ProviderResilienceOptions Fast = new()
    {
        MaxRetries = 3,
        BaseDelay = TimeSpan.FromMilliseconds(1),
        MinimumThroughput = 50,
        FailureRatio = 1.0,
        SamplingDuration = TimeSpan.FromSeconds(30),
        BreakDuration = TimeSpan.FromSeconds(30),
    };

    [Fact]
    public async Task Retries_transient_failures_and_returns_the_eventual_answer()
    {
        var inner = new ScriptedChatClient(
            () => throw new HttpRequestException("connection reset"),
            () => throw new TimeoutException("slow"),
            () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "done")));
        using var client = new ResilientChatClient(inner, Fast);

        ChatResponse response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

        Assert.Equal("done", response.Text);
        Assert.Equal(3, inner.Calls);
    }

    [Fact]
    public async Task Does_not_retry_failures_that_are_not_transient()
    {
        var inner = new ScriptedChatClient(() => throw new InvalidOperationException("bad request"));
        using var client = new ResilientChatClient(inner, Fast);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]));
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Gives_up_after_the_configured_retries()
    {
        var inner = new ScriptedChatClient(() => throw new HttpRequestException("down"));
        using var client = new ResilientChatClient(inner, Fast with { MaxRetries = 2 });

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]));
        Assert.Equal(3, inner.Calls);
    }

    [Fact]
    public async Task Opens_the_circuit_after_repeated_failures_and_stops_calling_the_provider()
    {
        var inner = new ScriptedChatClient(() => throw new HttpRequestException("down"));
        var options = new ProviderResilienceOptions
        {
            MaxRetries = 0,
            MinimumThroughput = 2,
            FailureRatio = 0.5,
            // A wide window keeps both failures inside it even on a slow or heavily loaded machine.
            SamplingDuration = TimeSpan.FromMinutes(30),
            BreakDuration = TimeSpan.FromMinutes(1),
        };
        using var client = new ResilientChatClient(inner, options);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "1")]));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "2")]));
        await Assert.ThrowsAnyAsync<BrokenCircuitException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "3")]));

        Assert.Equal(2, inner.Calls);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException), true)]
    [InlineData(typeof(TimeoutException), true)]
    [InlineData(typeof(TaskCanceledException), true)]
    [InlineData(typeof(InvalidOperationException), false)]
    public void Classifies_exceptions(Type exceptionType, bool transient)
    {
        var exception = (Exception)Activator.CreateInstance(exceptionType)!;
        Assert.Equal(transient, ResilientChatClient.IsTransient(exception, CancellationToken.None));
    }

    [Fact]
    public void A_cancelled_caller_is_never_retried()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        Assert.False(ResilientChatClient.IsTransient(new TaskCanceledException(), source.Token));
    }

    /// <summary>Answers each call with the next scripted step; the last step repeats.</summary>
    private sealed class ScriptedChatClient(params Func<ChatResponse>[] steps) : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Func<ChatResponse> step = steps[Math.Min(Calls, steps.Length - 1)];
            Calls++;
            return Task.FromResult(step());
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
