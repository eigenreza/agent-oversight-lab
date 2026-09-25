using Oversight.Governance.Audit;

namespace Oversight.UnitTests;

public sealed class AuditLogTests
{
    private static AuditLog ThreeEvents(string? path = null)
    {
        var log = new AuditLog(path);
        log.Append(AuditEventKind.ReportReceived, "RPT-001", null, "intake", "report from lars.eikeland@skarvheim.example");
        log.Append(AuditEventKind.ActionProposed, "RPT-001", "RPT-001-A01", "agent", "proposed create_case", new Dictionary<string, string> { ["arguments"] = "{}" });
        log.Append(AuditEventKind.PolicyDecided, "RPT-001", "RPT-001-A01", "policy:rules", "Execute create_case: passed all guardrails");
        return log;
    }

    [Fact]
    public void Entries_chain_from_the_genesis_hash()
    {
        AuditLog log = ThreeEvents();
        IReadOnlyList<AuditEvent> events = log.Events;

        Assert.Equal(AuditLog.GenesisHash, events[0].PreviousHash);
        Assert.Equal(events[0].Hash, events[1].PreviousHash);
        Assert.Equal(events[1].Hash, events[2].PreviousHash);
        Assert.Equal(events[2].Hash, log.HeadHash);
        Assert.True(log.Verify().IsIntact);
        Assert.Equal(3, log.Verify().EntriesChecked);
    }

    [Fact]
    public void Editing_an_entry_breaks_the_chain_at_that_entry()
    {
        var events = ThreeEvents().Events.ToList();
        events[1] = events[1] with { Summary = "proposed order_part" };

        AuditVerification result = AuditLog.Verify(events);

        Assert.False(result.IsIntact);
        Assert.Equal(2, result.BrokenAtSequence);
        Assert.Contains("edited", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Removing_an_entry_breaks_the_chain()
    {
        var events = ThreeEvents().Events.ToList();
        events.RemoveAt(1);

        AuditVerification result = AuditLog.Verify(events);

        Assert.False(result.IsIntact);
        Assert.Equal(2, result.BrokenAtSequence);
    }

    [Fact]
    public void Reordering_entries_breaks_the_chain()
    {
        var events = ThreeEvents().Events.ToList();
        (events[1], events[2]) = (events[2], events[1]);

        Assert.False(AuditLog.Verify(events).IsIntact);
    }

    [Fact]
    public void Personal_data_is_redacted_before_hashing()
    {
        AuditLog log = ThreeEvents();

        Assert.DoesNotContain("lars.eikeland", log.Events[0].Summary, StringComparison.Ordinal);
        Assert.Contains("[email]@skarvheim.example", log.Events[0].Summary, StringComparison.Ordinal);
        Assert.True(log.Verify().IsIntact);
    }

    [Fact]
    public void A_file_backed_log_survives_a_reload_and_keeps_chaining()
    {
        string path = Path.Combine(Path.GetTempPath(), "oversight-audit-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            AuditLog first = ThreeEvents(path);
            string head = first.HeadHash;

            var reloaded = new AuditLog(path);
            Assert.Equal(3, reloaded.Count);
            Assert.Equal(head, reloaded.HeadHash);
            Assert.True(reloaded.Verify().IsIntact);

            AuditEvent fourth = reloaded.Append(AuditEventKind.ActionExecuted, "RPT-001", "RPT-001-A01", "executor", "create_case: Case CASE-24045 opened");
            Assert.Equal(4, fourth.Sequence);
            Assert.Equal(head, fourth.PreviousHash);
            Assert.True(AuditLog.Verify(AuditLog.ReadFile(path)).IsIntact);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Empty_log_verifies_as_intact()
    {
        var log = new AuditLog();

        Assert.True(log.Verify().IsIntact);
        Assert.Equal(AuditLog.GenesisHash, log.HeadHash);
    }
}
