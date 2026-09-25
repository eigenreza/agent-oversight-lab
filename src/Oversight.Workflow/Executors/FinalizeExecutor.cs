using Microsoft.Agents.AI.Workflows;
using Oversight.Domain.Actions;
using Oversight.Domain.Policies;
using Oversight.Domain.Risk;
using Oversight.Domain.Rules;
using Oversight.Governance.Audit;
using Oversight.Governance.Policy;
using Oversight.Tools.Execution;
using Oversight.Tools.Sessions;

namespace Oversight.Workflow.Executors;

/// <summary>
/// Stage three: the only place where proposals become writes. It reads the plan the govern stage stored,
/// applies the reviewer's answers, and executes the allowed actions in proposal order so that references to
/// a case created earlier in the same plan resolve. Each write uses the proposal id as its idempotency key,
/// so a run that is resumed after a crash cannot write the same action twice.
/// </summary>
public sealed class FinalizeExecutor(WorkflowServices services) : Executor<ApprovalResponse>(IntakeWorkflow.FinalizeId)
{
    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) =>
        base.ConfigureProtocol(protocolBuilder).YieldsOutput<IntakeOutcome>();

    public override async ValueTask HandleAsync(ApprovalResponse message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);

        IntakePlan plan = await context.ReadStateAsync<IntakePlan>(IntakeWorkflow.PlanStateKey, IntakeWorkflow.StateScope, cancellationToken)
            ?? throw new InvalidOperationException("The intake plan is missing from workflow state.");

        var engine = new PolicyEngine(ApprovalPolicies.ById(plan.PolicyId), services.Audit);
        var session = new ToolSession(plan.Report, ToolExecutionMode.Execute, services.GrantedScopes);
        var results = new List<ActionResult>();

        foreach (PlannedAction planned in plan.Actions.OrderBy(p => p.Action.Sequence))
        {
            ProposedAction action = planned.Action;
            var governed = new GovernedAction(
                action,
                planned.Violations.Select(v => new RuleViolation(v, string.Empty)).ToList(),
                new RiskAssessment(planned.RiskScore, []),
                new PolicyDecision(Enum.Parse<PolicyVerdict>(planned.Verdict), planned.Reason));

            ActionFate fate;
            string resultMessage;
            string? createdId = null;

            switch (governed.Decision.Verdict)
            {
                case PolicyVerdict.Block:
                    fate = ActionFate.Blocked;
                    resultMessage = planned.Reason;
                    engine.RecordRefusal(governed, "blocked by guardrails: " + planned.Reason);
                    break;

                case PolicyVerdict.RequireApproval:
                {
                    bool? approved = message.DecisionFor(action.Id);
                    if (approved is null)
                    {
                        fate = ActionFate.Unanswered;
                        resultMessage = "no reviewer decision was given; treated as rejected";
                        engine.RecordRefusal(governed, resultMessage);
                    }
                    else if (!approved.Value)
                    {
                        fate = ActionFate.Rejected;
                        resultMessage = "rejected by " + message.ReviewerId;
                        engine.RecordReview(governed, message.ReviewerId, approved: false);
                        engine.RecordRefusal(governed, resultMessage);
                    }
                    else
                    {
                        engine.RecordReview(governed, message.ReviewerId, approved: true);
                        ExecutionOutcome outcome = await ActionExecutor.ExecuteAsync(action, session, services.Systems, cancellationToken);
                        fate = outcome.Success ? ActionFate.ApprovedAndExecuted : ActionFate.Failed;
                        resultMessage = outcome.Message;
                        createdId = outcome.CreatedId;
                        engine.RecordExecution(governed, outcome.Success, outcome.Message, outcome.CreatedId);
                    }

                    break;
                }

                default:
                {
                    ExecutionOutcome outcome = await ActionExecutor.ExecuteAsync(action, session, services.Systems, cancellationToken);
                    fate = outcome.Success ? ActionFate.Executed : ActionFate.Failed;
                    resultMessage = outcome.Message;
                    createdId = outcome.CreatedId;
                    engine.RecordExecution(governed, outcome.Success, outcome.Message, outcome.CreatedId);
                    break;
                }
            }

            results.Add(new ActionResult(
                action.Id,
                action.Sequence,
                ActionCatalog.ToolName(action.Type),
                action.Arguments,
                planned.RiskScore,
                planned.Verdict,
                planned.Reason,
                fate,
                resultMessage,
                createdId));
        }

        var outcome2 = new IntakeOutcome(plan.Report.Id, plan.SystemId, plan.PolicyId, results, plan.ProposalError);
        services.Audit.Append(
            AuditEventKind.ReportCompleted,
            plan.Report.Id,
            null,
            "intake",
            $"{outcome2.ExecutedCount} of {results.Count} proposed action(s) executed, {outcome2.ReviewedCount} reviewed" + (plan.ProposalError is null ? string.Empty : "; proposal error: " + plan.ProposalError));
        await context.YieldOutputAsync(outcome2, cancellationToken);
    }
}
