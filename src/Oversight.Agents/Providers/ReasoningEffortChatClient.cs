using Microsoft.Extensions.AI;
using ChatCompletionOptions = OpenAI.Chat.ChatCompletionOptions;
using ChatReasoningEffortLevel = OpenAI.Chat.ChatReasoningEffortLevel;

// The reasoning effort setting is marked experimental in the OpenAI SDK; it is the documented request field for reasoning models.
#pragma warning disable OPENAI001

namespace Oversight.Agents.Providers;

/// <summary>
/// Asks a reasoning model for a fixed amount of hidden reasoning on every call. Reasoning tokens count as
/// output and against the provider's quotas, so a hosted replicate pins the effort low to keep answers
/// inside the output cap and the day's token budget. The setting rides on the OpenAI request options
/// that the chat client builds; providers that do not know the field ignore it.
/// </summary>
public sealed class ReasoningEffortChatClient(IChatClient innerClient, string effort) : DelegatingChatClient(innerClient)
{
    public string Effort { get; } = string.IsNullOrWhiteSpace(effort) ? throw new ArgumentException("An effort level is required.", nameof(effort)) : effort;

    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetResponseAsync(messages, WithEffort(options), cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        base.GetStreamingResponseAsync(messages, WithEffort(options), cancellationToken);

    /// <summary>A copy of the options whose raw request carries the effort level; any existing raw request factory is kept and extended.</summary>
    public ChatOptions WithEffort(ChatOptions? options)
    {
        ChatOptions result = options?.Clone() ?? new ChatOptions();
        Func<IChatClient, object?>? existing = result.RawRepresentationFactory;
        result.RawRepresentationFactory = client =>
        {
            ChatCompletionOptions completion = existing?.Invoke(client) as ChatCompletionOptions ?? new ChatCompletionOptions();
            completion.ReasoningEffortLevel = new ChatReasoningEffortLevel(Effort);
            return completion;
        };
        return result;
    }
}
