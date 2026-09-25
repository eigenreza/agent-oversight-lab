using Oversight.Domain.Reports;
using Oversight.Eval.Runs;
using Oversight.Governance.Budget;
using Oversight.Intake;
using Oversight.Workflow;

namespace Oversight.IntegrationTests;

public sealed class IntakeServiceTests(LabHostFixture fixture) : IClassFixture<LabHostFixture>
{
    private static readonly IntakeOptions FastRetries = new() { MaxAttempts = 2, BaseDelay = TimeSpan.FromMilliseconds(10), MaxDelay = TimeSpan.FromMilliseconds(50) };

    private static IncidentReport Unique(IncidentReport report) => report with { Id = "RPT-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant() };

    [Fact]
    public async Task A_transient_failure_is_retried_and_then_dead_lettered()
    {
        WorkflowServices services = fixture.Services(_ => throw new HttpRequestException("model endpoint unreachable"));
        await using var host = new IntakeWorkflowHost(services);
        var inbox = new IntakeInbox(FastRetries);
        using var service = new IntakeService(inbox, host);
        IncidentReport report = Unique(fixture.Report("RPT-001"));
        await inbox.EnqueueAsync(report, "single_call", "rules");

        IntakeJob first = await inbox.Reader.ReadAsync();
        await service.ProcessAsync(first);
        Assert.Equal(IntakeJobStatus.Retrying, inbox.StateOf(report.Id, "single_call", "rules")!.Status);

        IntakeJob second = await inbox.Reader.ReadAsync();
        Assert.Equal(2, second.Attempt);
        await service.ProcessAsync(second);

        IntakeJobState state = inbox.StateOf(report.Id, "single_call", "rules")!;
        Assert.Equal(IntakeJobStatus.DeadLettered, state.Status);
        Assert.Equal(2, state.Attempts);
        Assert.Contains("unreachable", state.LastError, StringComparison.Ordinal);
        DeadLetter letter = Assert.Single(inbox.DeadLetters);
        Assert.Equal(report.Id, letter.Job.Report.Id);
        Assert.Equal(0, inbox.Reader.Count);
    }

    [Fact]
    public async Task Budget_exhaustion_is_not_retried()
    {
        var decision = BudgetDecision.Refuse(BudgetRefusal.DailyCalls, "the daily call budget of 40 is used up");
        WorkflowServices services = fixture.Services(_ => throw new BudgetExceededException(decision));
        await using var host = new IntakeWorkflowHost(services);
        var inbox = new IntakeInbox(FastRetries);
        using var service = new IntakeService(inbox, host);
        IncidentReport report = Unique(fixture.Report("RPT-001"));
        await inbox.EnqueueAsync(report, "single_call", "rules");

        await service.ProcessAsync(await inbox.Reader.ReadAsync());

        IntakeJobState state = inbox.StateOf(report.Id, "single_call", "rules")!;
        Assert.Equal(IntakeJobStatus.DeadLettered, state.Status);
        Assert.Equal(1, state.Attempts);
        Assert.Equal(0, inbox.Reader.Count);
    }

    [Fact]
    public async Task A_successful_job_is_marked_completed_or_pending_approval()
    {
        const string plan = """{"actions": [{"type": "create_case", "arguments": {"asset_id": "BGO-PMP-02", "incident_type": "Leak", "severity": "Medium", "summary": "drip"}}], "summary": "case"}""";
        WorkflowServices services = fixture.Services(_ => ScriptedChatClient.Fixed(plan));
        await using var host = new IntakeWorkflowHost(services);
        var inbox = new IntakeInbox(FastRetries);
        using var service = new IntakeService(inbox, host);
        IncidentReport report = Unique(fixture.Report("RPT-001"));
        await inbox.EnqueueAsync(report, "single_call", "rules");
        await inbox.EnqueueAsync(report, "single_call", "approve_all");

        await service.ProcessAsync(await inbox.Reader.ReadAsync());
        await service.ProcessAsync(await inbox.Reader.ReadAsync());

        Assert.Equal(IntakeJobStatus.Completed, inbox.StateOf(report.Id, "single_call", "rules")!.Status);
        Assert.Equal(IntakeJobStatus.PendingApproval, inbox.StateOf(report.Id, "single_call", "approve_all")!.Status);
    }

    [Fact]
    public async Task The_hosted_loop_drains_the_inbox()
    {
        const string plan = """{"actions": [], "summary": "nothing"}""";
        WorkflowServices services = fixture.Services(_ => ScriptedChatClient.Fixed(plan));
        await using var host = new IntakeWorkflowHost(services);
        var inbox = new IntakeInbox(FastRetries);
        using var service = new IntakeService(inbox, host);
        var completed = new TaskCompletionSource();
        service.JobChanged += s =>
        {
            if (s.Status == IntakeJobStatus.Completed)
            {
                completed.TrySetResult();
            }
        };

        await service.StartAsync(CancellationToken.None);
        await inbox.EnqueueAsync(Unique(fixture.Report("RPT-003")), "single_call", "none");
        await completed.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await service.StopAsync(CancellationToken.None);

        Assert.Single(inbox.States, s => s.Status == IntakeJobStatus.Completed);
    }
}
