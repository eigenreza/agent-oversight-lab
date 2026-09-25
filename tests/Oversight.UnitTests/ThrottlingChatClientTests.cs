using System.Diagnostics;
using Microsoft.Extensions.AI;
using Oversight.Agents.Providers;

namespace Oversight.UnitTests;

public sealed class ThrottlingChatClientTests
{
    private static readonly ChatMessage[] Prompt = [new ChatMessage(ChatRole.User, "hello")];

    [Fact]
    public async Task Consecutive_calls_are_spaced_by_at_least_the_interval()
    {
        var inner = new RecordingChatClient();
        using var client = new ThrottlingChatClient(inner, TimeSpan.FromMilliseconds(200));

        var stopwatch = Stopwatch.StartNew();
        await client.GetResponseAsync(Prompt);
        await client.GetResponseAsync(Prompt);
        await client.GetResponseAsync(Prompt);
        stopwatch.Stop();

        Assert.Equal(3, inner.Calls);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(380), $"three calls took only {stopwatch.Elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public async Task Inactive_options_pass_calls_straight_through()
    {
        var inner = new RecordingChatClient();
        using var client = new ThrottlingChatClient(inner, ThrottleOptions.None);

        var stopwatch = Stopwatch.StartNew();
        for (int i = 0; i < 5; i++)
        {
            await client.GetResponseAsync(Prompt);
        }

        stopwatch.Stop();

        Assert.Equal(5, inner.Calls);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(150), $"five calls took {stopwatch.Elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public async Task The_first_call_does_not_wait()
    {
        var inner = new RecordingChatClient();
        using var client = new ThrottlingChatClient(inner, TimeSpan.FromSeconds(5));

        var stopwatch = Stopwatch.StartNew();
        await client.GetResponseAsync(Prompt);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"the first call waited {stopwatch.Elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public async Task Calls_wait_when_the_tokens_started_in_the_window_would_exceed_the_ceiling()
    {
        var inner = new RecordingChatClient();
        var options = new ThrottleOptions { TokensPerMinute = 100, Window = TimeSpan.FromMilliseconds(300) };
        using var client = new ThrottlingChatClient(inner, options);
        ChatMessage[] large = [new ChatMessage(ChatRole.User, new string('x', 400))];

        Assert.Equal(100, ThrottlingChatClient.Estimate(large, null));

        var stopwatch = Stopwatch.StartNew();
        await client.GetResponseAsync(large);
        await client.GetResponseAsync(large);
        await client.GetResponseAsync(large);
        stopwatch.Stop();

        // The first call fills the window; the second waits for it to leave, the third waits for the second.
        Assert.Equal(3, inner.Calls);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(550), $"three calls took only {stopwatch.Elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public async Task A_request_larger_than_the_whole_window_still_goes_through()
    {
        var inner = new RecordingChatClient();
        var options = new ThrottleOptions { TokensPerMinute = 10, Window = TimeSpan.FromSeconds(30) };
        using var client = new ThrottlingChatClient(inner, options);
        ChatMessage[] large = [new ChatMessage(ChatRole.User, new string('x', 400))];

        var stopwatch = Stopwatch.StartNew();
        await client.GetResponseAsync(large);
        stopwatch.Stop();

        Assert.Equal(1, inner.Calls);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"the oversized call waited {stopwatch.Elapsed.TotalMilliseconds:0} ms");
    }

    [Fact]
    public void The_estimate_counts_prompt_text_tool_calls_and_results_plus_the_output_cap()
    {
        ChatMessage[] messages =
        [
            new ChatMessage(ChatRole.System, new string('s', 80)),
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", "search_assets", new Dictionary<string, object?> { ["query"] = new string('q', 30) })]),
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call-1", new string('r', 120))]),
        ];

        long estimate = ThrottlingChatClient.Estimate(messages, new ChatOptions { MaxOutputTokens = 50 });

        // 80 + (13 + 5 + 30) + 120 = 248 characters, 62 tokens, plus the cap.
        Assert.Equal(112, estimate);
    }

    private sealed class RecordingChatClient : IChatClient
    {
        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
