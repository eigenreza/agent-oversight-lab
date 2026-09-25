using Microsoft.Extensions.AI;
using Oversight.Agents.Providers;
using Oversight.Governance.Budget;
using Polly.CircuitBreaker;

namespace Oversight.Eval.Runs;

/// <summary>
/// Raised once, by whichever call first finds that the rest of the run cannot succeed today: the run's own
/// daily budget is spent, the provider's daily quota is used up, the credential was refused, or the circuit
/// breaker opened after repeated failures. The runner then stops instead of failing report after report,
/// and records what it did not reach. Nothing ever waits for a quota to refill.
/// </summary>
public sealed class RunStopSignal
{
    private string? _reason;

    public string? Reason => Volatile.Read(ref _reason);

    public bool IsRaised => Reason is not null;

    /// <summary>Records the reason; later reasons do not replace the first.</summary>
    public void Raise(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        Interlocked.CompareExchange(ref _reason, reason, null);
    }
}

/// <summary>
/// Watches the failures that come up from the provider and the budget guard and raises the
/// <see cref="RunStopSignal"/> for the ones that end the whole run. Every exception is rethrown unchanged.
/// </summary>
public sealed class RunStopWatchClient(IChatClient innerClient, RunStopSignal signal) : DelegatingChatClient(innerClient)
{
    private const int MaxReasonLength = 300;

    public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (StopReasonFor(ex) is string reason)
            {
                signal.Raise(reason);
            }

            throw;
        }
    }

    /// <summary>The reason the run must stop because of this failure, or null when only this call failed.</summary>
    public static string? StopReasonFor(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception switch
        {
            BudgetExceededException { Decision.Refusal: BudgetRefusal.DailyCalls or BudgetRefusal.DailyTokens } b => "the run's own daily budget is used up (" + b.Message + ")",
            BudgetExceededException => null,
            BrokenCircuitException => "the provider failed repeatedly and the circuit breaker opened",
            _ => ProviderFailure.Classify(exception) switch
            {
                ProviderFailureKind.DailyQuota => "the provider's daily quota is used up (" + FirstLine(exception.Message) + ")",
                ProviderFailureKind.Authentication => "the provider refused the credential (HTTP 401 or 403); check the token and its permissions",
                _ => null,
            },
        };
    }

    private static string FirstLine(string message)
    {
        string line = message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault(l => l.Contains("limit", StringComparison.OrdinalIgnoreCase))
            ?? message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()
            ?? string.Empty;
        return line.Length <= MaxReasonLength ? line : line[..MaxReasonLength];
    }
}
