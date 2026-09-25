using Microsoft.Agents.AI.Workflows;
using Oversight.Domain.Actions;
using Oversight.Domain.Policies;
using Oversight.Domain.Rules;
using Oversight.Governance.Policy;

namespace Oversight.Workflow.Executors;

/// <summary>
/// Stage two: pass every proposal through the guardrails, the risk score and the chosen policy. The resulting
/// plan is stored in workflow state so it survives a restart, and the actions that need a person are sent out
/// through the approval port. When nothing needs review an empty request still goes out, so the host sees one
/// code path for every run.
/// </summary>
public sealed class GovernExecutor(WorkflowServices services) : Executor<ProposalBatch>(IntakeWorkflow.GovernId)
{
    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) =>
        base.ConfigureProtocol(protocolBuilder).SendsMessage<ApprovalRequest>();

    public override async ValueTask HandleAsync(ProposalBatch message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);

        var engine = new PolicyEngine(ApprovalPolicies.ById(message.PolicyId), services.Audit);
        var rules = new RuleContext(message.Report.SenderAddress, services.GrantedScopes, services.KnownSiteIds);
        var governanceContext = new GovernanceContext(rules, message.ProcedureDisagreement);

        var planned = new List<PlannedAction>();
        var gated = new List<GatedAction>();
        foreach (ProposedAction action in message.Proposals.OrderBy(a => a.Sequence))
        {
            GovernedAction governed = engine.Evaluate(action, governanceContext);
            planned.Add(new PlannedAction(
                action,
                governed.Decision.Verdict.ToString(),
                governed.Decision.Reason,
                governed.Risk.Score,
                governed.Risk.Explain(),
                governed.Violations.Select(v => v.RuleId).ToList()));
            if (governed.NeedsReview)
            {
                gated.Add(new GatedAction(
                    action.Id,
                    action.Sequence,
                    ActionCatalog.ToolName(action.Type),
                    action.Arguments,
                    action.Reason,
                    action.CitedProcedure,
                    governed.Risk.Score,
                    governed.Risk.Explain(),
                    governed.Decision.Reason));
            }
        }

        var plan = new IntakePlan(message.Report, message.SystemId, message.PolicyId, planned, message.Error);
        await context.QueueStateUpdateAsync(IntakeWorkflow.PlanStateKey, plan, IntakeWorkflow.StateScope, cancellationToken);
        await context.SendMessageAsync(new ApprovalRequest(message.Report.Id, message.SystemId, message.PolicyId, gated), cancellationToken);
    }
}
