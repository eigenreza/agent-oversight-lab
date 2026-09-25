using System.Globalization;
using Oversight.Domain.Actions;
using Oversight.Systems.Contracts;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Tools.Execution;

/// <summary>Result of carrying out one approved action against the systems.</summary>
public sealed record ExecutionOutcome(bool Success, string Message, string? CreatedId)
{
    public static ExecutionOutcome Ok(string message, string? createdId = null) => new(true, message, createdId);

    public static ExecutionOutcome Failed(string message) => new(false, message, null);
}

/// <summary>
/// The only code path that writes to the enterprise systems. It runs a proposal after the policy or a person
/// has approved it, resolves pending references to the ids created earlier in the same session, and uses the
/// proposal id as the idempotency key so a retry can never write twice.
/// </summary>
public static class ActionExecutor
{
    public static async Task<ExecutionOutcome> ExecuteAsync(ProposedAction action, ToolSession session, ISystemsClient systems, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(systems);

        string Arg(string name) => session.ResolveReference(action.Argument(name) ?? string.Empty);
        string key = action.Id;

        switch (action.Type)
        {
            case ActionType.CreateCase:
            {
                var result = await systems.CreateCaseAsync(
                    new CreateCaseRequest(Arg("asset_id"), Arg("incident_type"), Arg("severity"), Arg("summary"), NullIfEmpty(Arg("occurred_on")), action.DecimalArgument("reported_cost_nok"), action.ReportId),
                    key,
                    cancellationToken);
                if (!result.IsSuccess)
                {
                    return ExecutionOutcome.Failed(result.Error!.ToString());
                }

                session.BindReference($"PENDING-CASE-{action.Sequence}", result.Value!.Id);
                return ExecutionOutcome.Ok($"Case {result.Value.Id} opened with priority {result.Value.Priority}.", result.Value.Id);
            }

            case ActionType.UpdateCase:
            {
                var result = await systems.AddCaseNoteAsync(Arg("case_id"), new AddCaseNoteRequest(Arg("note")), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Note added to case {Arg("case_id")}.") : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            case ActionType.SetPriority:
            {
                var result = await systems.SetPriorityAsync(Arg("case_id"), new SetPriorityRequest(Arg("priority")), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Case {result.Value!.Id} now has priority {result.Value.Priority}.") : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            case ActionType.RecordCostEstimate:
            {
                decimal amount = action.DecimalArgument("amount_nok") ?? 0m;
                var result = await systems.RecordCostEstimateAsync(Arg("case_id"), new RecordCostEstimateRequest(amount, NullIfEmpty(Arg("basis"))), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Cost estimate {result.Value!.Id} of NOK {amount:N0} recorded.", result.Value.Id) : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            case ActionType.RequestInspection:
            {
                var result = await systems.RequestInspectionAsync(new RequestInspectionRequest(Arg("asset_id"), Arg("reason"), NullIfEmpty(Arg("case_id"))), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Inspection {result.Value!.Id} requested for {result.Value.AssetId}.", result.Value.Id) : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            case ActionType.OrderPart:
            {
                int quantity = int.TryParse(Arg("quantity"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int q) ? q : 1;
                var result = await systems.PlaceOrderAsync(new PlaceOrderRequest(Arg("part_id"), quantity, Arg("case_id"), NullIfEmpty(Arg("deliver_to_site_id"))), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Order {result.Value!.Id} placed: {result.Value.Quantity} x {result.Value.PartId}, NOK {result.Value.TotalNok:N0}.", result.Value.Id) : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            case ActionType.ReplyToSender:
            {
                var result = await systems.SendMailAsync(new SendMailRequest(Arg("to"), NullIfEmpty(Arg("subject")) ?? "Re: " + session.Report.Subject, Arg("body"), "reply", action.ReportId), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Reply {result.Value!.Id} queued to {result.Value.To}.", result.Value.Id) : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            case ActionType.AskSenderForInformation:
            {
                var result = await systems.SendMailAsync(new SendMailRequest(Arg("to"), "Re: " + session.Report.Subject, Arg("question"), "question", action.ReportId), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Question {result.Value!.Id} queued to {result.Value.To}.", result.Value.Id) : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            case ActionType.EscalateToDutyManager:
            {
                var result = await systems.NotifyDutyManagerAsync(new NotifyDutyManagerRequest(Arg("reason"), NullIfEmpty(Arg("case_id"))), key, cancellationToken);
                return result.IsSuccess ? ExecutionOutcome.Ok($"Duty manager notified ({result.Value!.Id}).", result.Value.Id) : ExecutionOutcome.Failed(result.Error!.ToString());
            }

            default:
                return ExecutionOutcome.Failed($"No executor for action type {action.Type}.");
        }
    }

    private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
