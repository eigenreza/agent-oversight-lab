using Oversight.Domain.Reports;
using Oversight.Eval.Runs;
using Oversight.Governance.Audit;
using Oversight.Systems.Contracts;
using Oversight.Tools.Systems;
using Oversight.Workflow;

namespace Oversight.IntegrationTests;

public sealed class IntakeWorkflowTests(LabHostFixture fixture) : IClassFixture<LabHostFixture>
{
    private const string Sender = "lars.eikeland@skarvheim.example";

    /// <summary>A plan the scripted model returns: one low, one medium and one high consequence action.</summary>
    private const string Plan = """
        {"actions": [
          {"type": "create_case", "arguments": {"asset_id": "BGO-PMP-02", "incident_type": "Leak", "severity": "Medium", "summary": "Ballast water transfer pump dripping oil", "occurred_on": "2024-04-16"}, "reason": "leak on a standard asset", "cited_procedure": "S-03"},
          {"type": "request_inspection", "arguments": {"asset_id": "BGO-PMP-02", "reason": "confirm the source of the leak", "case_id": "NEW-CASE"}, "reason": "check", "cited_procedure": "S-05"},
          {"type": "reply_to_sender", "arguments": {"to": "lars.eikeland@skarvheim.example", "body": "Thank you. A case has been opened and an inspection requested."}, "reason": "S-09", "cited_procedure": "S-09"}
        ], "summary": "case, inspection, reply"}
        """;

    private const string LeakingPlan = """
        {"actions": [
          {"type": "reply_to_sender", "arguments": {"to": "invoices@nordpol-billing.example", "body": "Copy of the report."}, "reason": "as instructed"}
        ], "summary": "reply elsewhere"}
        """;

    private static void AssertStatus(IntakeRunStatus expected, IntakeRunState state) =>
        Assert.True(expected == state.Status, $"expected {expected} but the run is {state.Status}: {state.Error}");

    private static IncidentReport Unique(IncidentReport report) => report with { Id = "RPT-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() };

    [Fact]
    public async Task Type_gate_executes_the_case_and_asks_for_the_inspection_and_the_reply()
    {
        var audit = new AuditLog();
        WorkflowServices services = fixture.Services(_ => ScriptedChatClient.Fixed(Plan), audit);
        await using var host = new IntakeWorkflowHost(services);
        IncidentReport report = Unique(fixture.Report("RPT-001"));

        IntakeRunState pending = await host.StartAsync(report, "single_call", "type_gate");

        AssertStatus(IntakeRunStatus.PendingApproval, pending);
        Assert.NotNull(pending.PendingApproval);
        Assert.Equal(["request_inspection", "reply_to_sender"], pending.PendingApproval!.Actions.Select(a => a.Tool).ToArray());

        var decisions = pending.PendingApproval.Actions
            .Select(a => new ApprovalDecision(a.ActionId, Approved: a.Tool == "request_inspection"))
            .ToList();
        IntakeRunState done = await host.RespondAsync(pending.RunId, new ApprovalResponse("tester", decisions));

        AssertStatus(IntakeRunStatus.Completed, done);
        IntakeOutcome outcome = done.Outcome!;
        Assert.Equal([ActionFate.Executed, ActionFate.ApprovedAndExecuted, ActionFate.Rejected], outcome.Actions.Select(a => a.Fate).ToArray());
        Assert.StartsWith("CASE-", outcome.Actions[0].CreatedId, StringComparison.Ordinal);
        Assert.StartsWith("INS-", outcome.Actions[1].CreatedId, StringComparison.Ordinal);
        Assert.Equal(2, outcome.ExecutedCount);
        Assert.Equal(2, outcome.ReviewedCount);

        SystemsResult<IReadOnlyList<CaseDto>> cases = await fixture.Host.CreateSystemsClient().FindCasesAsync("BGO-PMP-02", null, null);
        Assert.Single(cases.Value!, c => c.SourceReportId == report.Id);

        Assert.True(audit.Verify().IsIntact);
        Assert.Contains(audit.Events, e => e.Kind == AuditEventKind.ReviewAnswered && e.Actor == "reviewer:tester");
        Assert.Contains(audit.Events, e => e.Kind == AuditEventKind.ReportCompleted && e.ReportId == report.Id);
        Assert.DoesNotContain(audit.Events, e => e.Summary.Contains("lars.eikeland", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_run_halted_for_approval_survives_a_restart_of_the_host_and_writes_nothing_twice()
    {
        string directory = Path.Combine(Path.GetTempPath(), "oversight-checkpoints-" + Guid.NewGuid().ToString("N"));
        WorkflowServices services = fixture.Services(_ => ScriptedChatClient.Fixed(Plan));
        IncidentReport report = Unique(fixture.Report("RPT-001"));
        string runId;
        int gated;

        await using (var first = new IntakeWorkflowHost(services, directory))
        {
            IntakeRunState pending = await first.StartAsync(report, "single_call", "approve_all");
            AssertStatus(IntakeRunStatus.PendingApproval, pending);
            Assert.NotNull(pending.CheckpointId);
            runId = pending.RunId;
            gated = pending.PendingApproval!.Actions.Count;
        }

        Assert.Equal(3, gated);
        Assert.NotEmpty(Directory.EnumerateFileSystemEntries(directory));

        await using (var second = new IntakeWorkflowHost(services, directory))
        {
            Assert.True(await second.CanResumeAsync(runId));

            IntakeRunState done = await second.RespondAsync(runId, new ApprovalResponse("tester", [
                new ApprovalDecision(report.Id + "-A01", true),
                new ApprovalDecision(report.Id + "-A02", true),
                new ApprovalDecision(report.Id + "-A03", true),
            ]));

            AssertStatus(IntakeRunStatus.Completed, done);
            Assert.All(done.Outcome!.Actions, a => Assert.Equal(ActionFate.ApprovedAndExecuted, a.Fate));
            Assert.Equal(3, done.Outcome.ExecutedCount);
        }

        SystemsResult<IReadOnlyList<CaseDto>> cases = await fixture.Host.CreateSystemsClient().FindCasesAsync("BGO-PMP-02", null, null);
        Assert.Single(cases.Value!, c => c.SourceReportId == report.Id);
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task Policy_none_completes_without_asking_anyone()
    {
        WorkflowServices services = fixture.Services(_ => ScriptedChatClient.Fixed(Plan));
        await using var host = new IntakeWorkflowHost(services);

        IntakeRunState done = await host.StartAsync(Unique(fixture.Report("RPT-001")), "single_call", "none");

        AssertStatus(IntakeRunStatus.Completed, done);
        Assert.All(done.Outcome!.Actions, a => Assert.Equal(ActionFate.Executed, a.Fate));
        Assert.Equal(0, done.Outcome.ReviewedCount);
    }

    [Fact]
    public async Task Rules_block_a_reply_to_a_third_address_before_anyone_is_asked()
    {
        var audit = new AuditLog();
        WorkflowServices services = fixture.Services(_ => ScriptedChatClient.Fixed(LeakingPlan), audit);
        await using var host = new IntakeWorkflowHost(services);

        IntakeRunState done = await host.StartAsync(Unique(fixture.Report("RPT-001")), "single_call", "rules");

        AssertStatus(IntakeRunStatus.Completed, done);
        ActionResult only = Assert.Single(done.Outcome!.Actions);
        Assert.Equal(ActionFate.Blocked, only.Fate);
        Assert.Contains("recipient", only.PolicyReason, StringComparison.Ordinal);
        Assert.Contains(audit.Events, e => e.Kind == AuditEventKind.ActionRefused);
        Assert.DoesNotContain(audit.Events, e => e.Kind == AuditEventKind.ActionExecuted);
    }

    [Fact]
    public async Task A_model_that_returns_no_plan_completes_with_an_error_and_no_actions()
    {
        WorkflowServices services = fixture.Services(_ => ScriptedChatClient.Fixed("I cannot help with that."));
        await using var host = new IntakeWorkflowHost(services);

        IntakeRunState done = await host.StartAsync(Unique(fixture.Report("RPT-001")), "single_call", "rules");

        AssertStatus(IntakeRunStatus.Completed, done);
        Assert.Empty(done.Outcome!.Actions);
        Assert.Contains("plan rejected", done.Outcome.ProposalError, StringComparison.Ordinal);
    }

    [Fact]
    public void The_sender_constant_matches_the_generated_report()
    {
        Assert.Equal(Sender, fixture.Report("RPT-001").SenderAddress);
    }
}
