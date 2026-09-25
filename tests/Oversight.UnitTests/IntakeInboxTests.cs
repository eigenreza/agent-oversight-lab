using Oversight.Intake;

namespace Oversight.UnitTests;

public sealed class IntakeInboxTests
{
    [Fact]
    public async Task The_same_report_system_and_policy_is_queued_once()
    {
        var inbox = new IntakeInbox();
        var report = TestActions.Report();

        Assert.True(await inbox.EnqueueAsync(report, "agent", "rules"));
        Assert.False(await inbox.EnqueueAsync(report, "agent", "rules"));
        Assert.True(await inbox.EnqueueAsync(report, "single_call", "rules"));
        Assert.True(await inbox.EnqueueAsync(report, "agent", "type_gate"));

        Assert.Equal(3, inbox.Reader.Count);
        Assert.Equal(3, inbox.States.Count);
        Assert.All(inbox.States, s => Assert.Equal(IntakeJobStatus.Queued, s.Status));
    }

    [Fact]
    public async Task Jobs_come_out_in_order_with_attempt_one()
    {
        var inbox = new IntakeInbox();
        await inbox.EnqueueAsync(TestActions.Report(), "agent", "rules");
        await inbox.EnqueueAsync(TestActions.Report() with { Id = "RPT-901" }, "agent", "rules");

        IntakeJob first = await inbox.Reader.ReadAsync();
        IntakeJob second = await inbox.Reader.ReadAsync();

        Assert.Equal("RPT-900", first.Report.Id);
        Assert.Equal("RPT-901", second.Report.Id);
        Assert.Equal(1, first.Attempt);
    }

    [Theory]
    [InlineData(1, 2.0, 2.4)]
    [InlineData(2, 4.0, 4.8)]
    [InlineData(3, 8.0, 9.6)]
    [InlineData(10, 30.0, 36.0)]
    public void Retry_delay_doubles_with_jitter_and_is_capped(int attempt, double minSeconds, double maxSeconds)
    {
        var options = new IntakeOptions { BaseDelay = TimeSpan.FromSeconds(2), MaxDelay = TimeSpan.FromSeconds(30) };

        for (int i = 0; i < 50; i++)
        {
            TimeSpan delay = IntakeService.DelayFor(attempt, options, new Random(i));
            Assert.InRange(delay.TotalSeconds, minSeconds, maxSeconds);
        }
    }
}
