using Microsoft.Extensions.AI;
using Oversight.Eval.Runs;
using Oversight.Governance.Budget;
using Polly.CircuitBreaker;

namespace Oversight.UnitTests;

public sealed class RunStopTests
{
    [Fact]
    public void A_daily_budget_refusal_stops_the_run_and_a_per_run_refusal_does_not()
    {
        var daily = new BudgetExceededException(BudgetDecision.Refuse(BudgetRefusal.DailyCalls, "the daily call budget of 140 is used up"));
        var perRun = new BudgetExceededException(BudgetDecision.Refuse(BudgetRefusal.RunCalls, "this run already made 24 calls; the limit is 24"));

        Assert.Contains("daily budget", RunStopWatchClient.StopReasonFor(daily), StringComparison.Ordinal);
        Assert.Null(RunStopWatchClient.StopReasonFor(perRun));
    }

    [Fact]
    public void Ordinary_failures_do_not_stop_the_run()
    {
        Assert.Null(RunStopWatchClient.StopReasonFor(new HttpRequestException("reset")));
        Assert.Null(RunStopWatchClient.StopReasonFor(new TimeoutException("slow")));
        Assert.Null(RunStopWatchClient.StopReasonFor(new InvalidOperationException("plan rejected")));
    }

    [Fact]
    public void An_open_circuit_stops_the_run()
    {
        Assert.NotNull(RunStopWatchClient.StopReasonFor(new BrokenCircuitException()));
    }

    [Fact]
    public async Task The_watching_client_raises_the_signal_once_and_rethrows()
    {
        var signal = new RunStopSignal();
        var inner = new ThrowingChatClient(new BudgetExceededException(BudgetDecision.Refuse(BudgetRefusal.DailyTokens, "the daily token budget would be exceeded")));
        using var client = new RunStopWatchClient(inner, signal);
        ChatMessage[] prompt = [new ChatMessage(ChatRole.User, "hello")];

        Assert.False(signal.IsRaised);
        await Assert.ThrowsAsync<BudgetExceededException>(() => client.GetResponseAsync(prompt));
        Assert.True(signal.IsRaised);
        string? first = signal.Reason;

        signal.Raise("a later reason");
        Assert.Equal(first, signal.Reason);
    }

    [Fact]
    public async Task A_failure_that_only_concerns_this_call_leaves_the_signal_alone()
    {
        var signal = new RunStopSignal();
        var inner = new ThrowingChatClient(new HttpRequestException("reset"));
        using var client = new RunStopWatchClient(inner, signal);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]));
        Assert.False(signal.IsRaised);
    }

    private sealed class ThrowingChatClient(Exception exception) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromException<ChatResponse>(exception);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
