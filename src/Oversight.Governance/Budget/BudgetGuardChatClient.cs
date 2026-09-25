using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace Oversight.Governance.Budget;

/// <summary>
/// Wraps a hosted model client so that every call is checked against the <see cref="BudgetGuard"/> before it is
/// sent and counted after it returns. A refused call throws <see cref="BudgetExceededException"/> and nothing is
/// sent. Token counts come from the provider's usage report; when it reports none, the call still counts as one.
/// </summary>
public sealed class BudgetGuardChatClient(IChatClient innerClient, BudgetGuard guard, string runId) : DelegatingChatClient(innerClient)
{
    private const int CharactersPerTokenEstimate = 4;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var list = messages.ToList();
        Check(list, options);
        ChatResponse response = await base.GetResponseAsync(list, options, cancellationToken);
        guard.Record(runId, response.Usage?.InputTokenCount ?? 0, response.Usage?.OutputTokenCount ?? 0);
        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        var list = messages.ToList();
        Check(list, options);
        long input = 0;
        long output = 0;
        await foreach (ChatResponseUpdate update in base.GetStreamingResponseAsync(list, options, cancellationToken))
        {
            foreach (UsageContent usage in update.Contents.OfType<UsageContent>())
            {
                input += usage.Details.InputTokenCount ?? 0;
                output += usage.Details.OutputTokenCount ?? 0;
            }

            yield return update;
        }

        guard.Record(runId, input, output);
    }

    private void Check(List<ChatMessage> messages, ChatOptions? options)
    {
        long estimated = messages.Sum(m => (long)m.Text.Length) / CharactersPerTokenEstimate + (options?.MaxOutputTokens ?? 0);
        BudgetDecision decision = guard.CheckCall(runId, estimated);
        if (!decision.Allowed)
        {
            throw new BudgetExceededException(decision);
        }
    }
}
