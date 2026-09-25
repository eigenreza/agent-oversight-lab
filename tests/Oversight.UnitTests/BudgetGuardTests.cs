using Microsoft.Extensions.AI;
using Oversight.Eval.Runs;
using Oversight.Governance.Budget;

namespace Oversight.UnitTests;

public sealed class BudgetGuardTests
{
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Daily_call_limit_refuses_the_call_after_the_limit()
    {
        var guard = new BudgetGuard(new BudgetOptions { MaxCallsPerDay = 2 });
        Assert.True(guard.BeginRun("r1").Allowed);

        Assert.True(guard.CheckCall("r1").Allowed);
        guard.Record("r1", 100, 10);
        Assert.True(guard.CheckCall("r1").Allowed);
        guard.Record("r1", 100, 10);

        BudgetDecision refused = guard.CheckCall("r1");
        Assert.False(refused.Allowed);
        Assert.Equal(BudgetRefusal.DailyCalls, refused.Refusal);
        Assert.Equal(0, guard.Snapshot().CallsRemaining);
    }

    [Fact]
    public void Per_run_limits_apply_only_to_that_run()
    {
        var guard = new BudgetGuard(new BudgetOptions { MaxCallsPerRun = 1, MaxConcurrentRuns = 2 });
        guard.BeginRun("a");
        guard.BeginRun("b");
        guard.Record("a", 10, 10);

        Assert.Equal(BudgetRefusal.RunCalls, guard.CheckCall("a").Refusal);
        Assert.True(guard.CheckCall("b").Allowed);
    }

    [Fact]
    public void Token_estimate_is_checked_against_the_daily_token_budget()
    {
        var guard = new BudgetGuard(new BudgetOptions { MaxTokensPerDay = 1_000 });
        guard.BeginRun("r");

        Assert.Equal(BudgetRefusal.DailyTokens, guard.CheckCall("r", estimatedTokens: 1_001).Refusal);
        Assert.True(guard.CheckCall("r", estimatedTokens: 1_000).Allowed);
    }

    [Fact]
    public void Concurrent_runs_are_limited()
    {
        var guard = new BudgetGuard(new BudgetOptions { MaxConcurrentRuns = 1 });

        Assert.True(guard.BeginRun("a").Allowed);
        Assert.Equal(BudgetRefusal.ConcurrentRuns, guard.BeginRun("b").Refusal);
        guard.EndRun("a");
        Assert.True(guard.BeginRun("b").Allowed);
    }

    [Fact]
    public void Counters_reset_when_the_utc_day_changes()
    {
        var clock = new FixedClock(new DateTimeOffset(2024, 6, 1, 23, 59, 0, TimeSpan.Zero));
        var guard = new BudgetGuard(new BudgetOptions { MaxCallsPerDay = 1 }, clock);
        guard.BeginRun("r");
        guard.Record("r", 1, 1);
        Assert.False(guard.CheckCall("r").Allowed);

        clock.Now = clock.Now.AddMinutes(2);

        Assert.True(guard.CheckCall("r").Allowed);
        Assert.Equal("2024-06-02", guard.Snapshot().Day);
        Assert.Equal(0, guard.Snapshot().CallsToday);
    }

    [Fact]
    public void State_is_persisted_and_reloaded()
    {
        string path = Path.Combine(Path.GetTempPath(), "oversight-budget-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var first = new BudgetGuard(new BudgetOptions { StatePath = path });
            first.BeginRun("r");
            first.Record("r", 500, 50);
            first.Record("r", 500, 50);

            var second = new BudgetGuard(new BudgetOptions { StatePath = path });

            Assert.Equal(2, second.Snapshot().CallsToday);
            Assert.Equal(1_100, second.Snapshot().TokensToday);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void An_unreadable_state_file_fails_closed()
    {
        string path = Path.Combine(Path.GetTempPath(), "oversight-budget-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, "{ this is not json");
            var guard = new BudgetGuard(new BudgetOptions { StatePath = path, MaxCallsPerDay = 5 });

            Assert.Equal(0, guard.Snapshot().CallsRemaining);
            Assert.Equal(BudgetRefusal.DailyCalls, guard.BeginRun("r").Refusal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Guarding_chat_client_refuses_before_sending_once_the_budget_is_spent()
    {
        var guard = new BudgetGuard(new BudgetOptions { MaxCallsPerDay = 1 });
        guard.BeginRun("r");
        var inner = ScriptedChatClient.Fixed("ok");
        var client = new BudgetGuardChatClient(inner, guard, "r");
        var messages = new[] { new ChatMessage(ChatRole.User, "hello") };

        ChatResponse first = await client.GetResponseAsync(messages);
        Assert.Equal("ok", first.Text);

        BudgetExceededException refused = await Assert.ThrowsAsync<BudgetExceededException>(() => client.GetResponseAsync(messages));
        Assert.Equal(BudgetRefusal.DailyCalls, refused.Decision.Refusal);
        Assert.Equal(1, inner.Calls);
    }
}
