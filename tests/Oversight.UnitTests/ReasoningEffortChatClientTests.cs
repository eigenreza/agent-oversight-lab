using Microsoft.Extensions.AI;
using Oversight.Agents.Providers;
using ChatCompletionOptions = OpenAI.Chat.ChatCompletionOptions;
using ChatReasoningEffortLevel = OpenAI.Chat.ChatReasoningEffortLevel;

// The reasoning effort setting is marked experimental in the OpenAI SDK; it is the documented request field for reasoning models.
#pragma warning disable OPENAI001

namespace Oversight.UnitTests;

public sealed class ReasoningEffortChatClientTests
{
    [Fact]
    public async Task The_effort_rides_on_the_raw_request_options()
    {
        var inner = new CapturingChatClient();
        using var client = new ReasoningEffortChatClient(inner, "low");

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], new ChatOptions { Temperature = 0 });

        ChatOptions captured = Assert.IsType<ChatOptions>(inner.Options);
        Assert.Equal(0, captured.Temperature);
        var raw = Assert.IsType<ChatCompletionOptions>(captured.RawRepresentationFactory!(inner));
        Assert.Equal(new ChatReasoningEffortLevel("low"), raw.ReasoningEffortLevel);
    }

    [Fact]
    public void An_existing_raw_request_factory_is_kept_and_extended()
    {
        using var client = new ReasoningEffortChatClient(new CapturingChatClient(), "medium");
        var options = new ChatOptions
        {
            RawRepresentationFactory = _ => new ChatCompletionOptions { Seed = 42 },
        };

        ChatOptions result = client.WithEffort(options);

        var raw = Assert.IsType<ChatCompletionOptions>(result.RawRepresentationFactory!(client));
        Assert.Equal(42, raw.Seed);
        Assert.Equal(new ChatReasoningEffortLevel("medium"), raw.ReasoningEffortLevel);
        Assert.Null(options.RawRepresentationFactory!(client) is ChatCompletionOptions original ? original.ReasoningEffortLevel : null);
    }

    [Fact]
    public void Missing_options_become_options_with_the_effort()
    {
        using var client = new ReasoningEffortChatClient(new CapturingChatClient(), "high");

        ChatOptions result = client.WithEffort(null);

        var raw = Assert.IsType<ChatCompletionOptions>(result.RawRepresentationFactory!(client));
        Assert.Equal(new ChatReasoningEffortLevel("high"), raw.ReasoningEffortLevel);
    }

    private sealed class CapturingChatClient : IChatClient
    {
        public ChatOptions? Options { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Options = options;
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
