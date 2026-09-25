using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Oversight.Eval.Runs;

/// <summary>
/// A stand-in for a model that answers with fixed text. Dry runs use it to exercise hosting, tools,
/// traces and metrics without any inference; tests use it to script specific answers.
/// </summary>
public sealed class ScriptedChatClient(Func<IEnumerable<ChatMessage>, ChatOptions?, string> script) : IChatClient
{
    public static ScriptedChatClient DryRun() => new((_, options) =>
        options?.Tools is { Count: > 0 }
            ? "Dry run: no model is connected, so no actions were proposed."
            : """{"actions": [], "summary": "Dry run: no model is connected, so no actions were proposed."}""");

    public static ScriptedChatClient Fixed(string text) => new((_, _) => text);

    public int Calls { get; private set; }

    public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls++;
        string text = script(messages, options);
        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            FinishReason = ChatFinishReason.Stop,
            ModelId = "scripted",
            Usage = new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 },
        };
        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ChatResponse response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (ChatResponseUpdate update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}
