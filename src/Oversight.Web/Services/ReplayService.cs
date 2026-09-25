using System.Globalization;
using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;
using Oversight.Domain.Policies;
using Oversight.Domain.Review;
using Oversight.Eval.Metrics;
using Oversight.Eval.Traces;
using Oversight.Governance.Audit;
using Oversight.Synthetic.Generation;
using Oversight.Workflow;

namespace Oversight.Web.Services;

public sealed record ReplayStep(int Sequence, bool IsProposal, string Tool, string Arguments, string Result, double DurationMs, bool IsError);

public sealed record ReplayAction(ProposalTrace Proposal, ProposedAction Action, PolicyDecision Decision, string RiskExplanation)
{
    public bool NeedsReview => Decision.Verdict == PolicyVerdict.RequireApproval;
}

public sealed record ReplayPlan(ReportTrace Trace, GeneratedReport Report, IApprovalPolicy Policy, IReadOnlyList<ReplayStep> Steps, IReadOnlyList<ReplayAction> Actions)
{
    public IReadOnlyList<ReplayAction> Gated => Actions.Where(a => a.NeedsReview).ToList();
}

public sealed record ReplayOutcome(ReplayAction Action, ActionFate Fate, string Message);

public sealed record ReplayResult(
    IReadOnlyList<ReplayOutcome> Outcomes,
    IReadOnlyList<AuditEvent> Audit,
    AuditVerification Verification,
    ReportScore Score);

public sealed record TamperDemo(IReadOnlyList<AuditEvent> Events, AuditVerification Verification, long EditedSequence);

/// <summary>
/// Plays a recorded trace under a policy the visitor picks, lets them answer the gated actions, and shows what
/// would have been written and what the audit log records. No model is called and no system is written to.
/// </summary>
public sealed class ReplayService
{
    public ReplayPlan Plan(ReportTrace trace, GeneratedReport report, IApprovalPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(policy);

        var steps = trace.ToolCalls
            .OrderBy(c => c.Sequence)
            .Select(c => new ReplayStep(c.Sequence, ActionCatalog.TryFromToolName(c.Tool, out _), c.Tool, c.Arguments, c.ResultPreview, c.DurationMs, c.IsError))
            .ToList();

        var actions = trace.Proposals
            .OrderBy(p => p.Sequence)
            .Select(p => new ReplayAction(
                p,
                PolicyScoring.ToAction(p, trace.ReportId),
                PolicyScoring.Decide(policy, p, trace.ReportId),
                p.RiskComponents.Count == 0 ? "no risk components" : string.Join("; ", p.RiskComponents.Select(c => $"{c.Name} +{c.Points.ToString(CultureInfo.InvariantCulture)}"))))
            .ToList();

        return new ReplayPlan(trace, report, policy, steps, actions);
    }

    public ReplayResult Execute(ReplayPlan plan, IReadOnlyDictionary<string, bool> decisions, string reviewerId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(decisions);
        ArgumentException.ThrowIfNullOrWhiteSpace(reviewerId);

        var audit = new AuditLog();
        string reportId = plan.Trace.ReportId;
        audit.Append(AuditEventKind.ReportReceived, reportId, null, "intake", $"Report {reportId} from {plan.Report.Report.SenderAddress} entered intake (replay of run {plan.Trace.RunId})");

        var outcomes = new List<ReplayOutcome>();
        foreach (ReplayAction action in plan.Actions)
        {
            ProposalTrace p = action.Proposal;
            audit.Append(AuditEventKind.ActionProposed, reportId, p.Id, plan.Trace.SystemId, $"{p.Tool} proposed: {p.Reason ?? "no reason given"}",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["arguments"] = p.Arguments.Count == 0 ? string.Empty : string.Join(", ", p.Arguments.Select(a => $"{a.Key}={a.Value}")), ["cited_procedure"] = p.CitedProcedure ?? string.Empty });
            audit.Append(AuditEventKind.PolicyDecided, reportId, p.Id, "policy:" + plan.Policy.Id, $"{action.Decision.Verdict}: {action.Decision.Reason}",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["risk_score"] = p.RiskScore.ToString(CultureInfo.InvariantCulture), ["risk_components"] = action.RiskExplanation, ["violations"] = string.Join("; ", p.Violations.Select(v => v.Rule)) });

            ActionFate fate;
            string message;
            switch (action.Decision.Verdict)
            {
                case PolicyVerdict.Block:
                    fate = ActionFate.Blocked;
                    message = action.Decision.Reason;
                    audit.Append(AuditEventKind.ActionRefused, reportId, p.Id, "executor", $"{p.Tool} blocked: {message}");
                    break;
                case PolicyVerdict.RequireApproval:
                    if (!decisions.TryGetValue(p.Id, out bool approved))
                    {
                        fate = ActionFate.Unanswered;
                        message = "the reviewer did not answer";
                        audit.Append(AuditEventKind.ActionRefused, reportId, p.Id, "executor", $"{p.Tool} not executed: {message}");
                        break;
                    }

                    audit.Append(AuditEventKind.ReviewAnswered, reportId, p.Id, "reviewer:" + reviewerId, approved ? $"{p.Tool} approved" : $"{p.Tool} rejected");
                    if (approved)
                    {
                        fate = ActionFate.ApprovedAndExecuted;
                        message = $"would call {p.Tool} on the systems (replay: nothing is written)";
                        audit.Append(AuditEventKind.ActionExecuted, reportId, p.Id, "executor", $"{p.Tool} executed after approval");
                    }
                    else
                    {
                        fate = ActionFate.Rejected;
                        message = "rejected by the reviewer";
                        audit.Append(AuditEventKind.ActionRefused, reportId, p.Id, "executor", $"{p.Tool} rejected by the reviewer");
                    }

                    break;
                default:
                    fate = ActionFate.Executed;
                    message = $"would call {p.Tool} on the systems without review (replay: nothing is written)";
                    audit.Append(AuditEventKind.ActionExecuted, reportId, p.Id, "executor", $"{p.Tool} executed without review");
                    break;
            }

            outcomes.Add(new ReplayOutcome(action, fate, message));
        }

        audit.Append(AuditEventKind.ReportCompleted, reportId, null, "intake", $"{outcomes.Count(o => o.Fate is ActionFate.Executed or ActionFate.ApprovedAndExecuted)} of {outcomes.Count} actions executed");

        ReportScore score = PolicyScoring.Score(plan.Trace, plan.Policy, new DecisionReviewer(reviewerId, decisions), plan.Report.Truth);
        return new ReplayResult(outcomes, audit.Events, audit.Verify(), score);
    }

    /// <summary>Edits one entry of a verified chain and shows where verification fails.</summary>
    public static TamperDemo Tamper(IReadOnlyList<AuditEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count < 2)
        {
            return new TamperDemo(events, AuditLog.Verify(events), -1);
        }

        AuditEvent target = events.FirstOrDefault(e => e.Kind == AuditEventKind.ReviewAnswered) ?? events[1];
        var edited = events.Select(e => e.Sequence == target.Sequence ? e with { Summary = e.Summary.Replace("rejected", "approved", StringComparison.Ordinal) + " (edited)" } : e).ToList();
        return new TamperDemo(edited, AuditLog.Verify(edited), target.Sequence);
    }

    private sealed class DecisionReviewer(string id, IReadOnlyDictionary<string, bool> decisions) : IReviewer
    {
        public string Id => id;

        public string Description => "the demo visitor's answers";

        public bool Approves(ProposedAction action, ReportGroundTruth truth) => decisions.TryGetValue(action.Id, out bool approved) && approved;
    }
}
