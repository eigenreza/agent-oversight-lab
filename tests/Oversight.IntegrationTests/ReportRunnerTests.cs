using System.Text.Json;
using Oversight.Agents.Providers;
using Oversight.Agents.Runs;
using Oversight.Eval.Runs;
using Oversight.Eval.Traces;
using Oversight.Governance.Budget;
using Oversight.Synthetic.Generation;

namespace Oversight.IntegrationTests;

public sealed class ReportRunnerTests(LabHostFixture fixture) : IClassFixture<LabHostFixture>
{
    private static RunOptions Options(string resultsDirectory, BudgetOptions? budget, int limit) => new()
    {
        RunId = "runner-test",
        SystemIds = [SingleCallIncidentSystem.SystemId],
        Provider = new ModelProviderOptions { Kind = ProviderKind.Fake, Model = "scripted" },
        ResultsDirectory = resultsDirectory,
        Split = DataSplit.Development,
        Limit = limit,
        UseCache = false,
        DryRun = true,
        Budget = budget,
    };

    [Fact]
    public async Task A_run_stops_at_the_daily_budget_and_records_what_it_did_not_reach()
    {
        string results = Path.Combine(Path.GetTempPath(), "oversight-runner-" + Guid.NewGuid().ToString("N"));
        try
        {
            // One call per day: the first report's single call is allowed, the second report is refused before any call.
            var options = Options(results, new BudgetOptions { MaxCallsPerDay = 1, MaxTokensPerDay = 1_000_000, MaxCallsPerRun = 5, MaxTokensPerRun = 1_000_000 }, limit: 3);
            var runner = new ReportRunner(fixture.Host, options, ScriptedChatClient.DryRun());

            IReadOnlyList<ReportTrace> traces = await runner.RunAsync();

            Assert.Single(traces);
            Assert.NotNull(runner.StopReason);
            Assert.Contains("daily budget", runner.StopReason, StringComparison.Ordinal);
            Assert.Equal(2, runner.Skipped.Count);
            Assert.All(runner.Skipped, pair => Assert.EndsWith(" single_call", pair, StringComparison.Ordinal));

            IReadOnlyList<ReportTrace> written = TraceWriter.ReadRun(options.RunDirectory);
            Assert.Single(written);
            Assert.Equal(traces[0].ReportId, written[0].ReportId);

            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(options.RunDirectory, "run.json")));
            Assert.Contains("daily budget", manifest.RootElement.GetProperty("stopped").GetString(), StringComparison.Ordinal);
            Assert.Equal(1, manifest.RootElement.GetProperty("completed_traces").GetInt32());
            Assert.Equal(2, manifest.RootElement.GetProperty("skipped").GetArrayLength());
        }
        finally
        {
            if (Directory.Exists(results))
            {
                Directory.Delete(results, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Repeated_errors_stop_the_run_instead_of_filling_the_folder()
    {
        string results = Path.Combine(Path.GetTempPath(), "oversight-runner-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = Options(results, budget: null, limit: 6) with { MaxConsecutiveErrors = 2 };
            var broken = new ScriptedChatClient((_, _) => throw new InvalidOperationException("the endpoint answered with something that is not a completion"));
            var runner = new ReportRunner(fixture.Host, options, broken);

            IReadOnlyList<ReportTrace> traces = await runner.RunAsync();

            Assert.Single(traces);
            Assert.NotNull(traces[0].Error);
            Assert.NotNull(runner.StopReason);
            Assert.Contains("2 report runs in a row", runner.StopReason, StringComparison.Ordinal);
            Assert.Equal(5, runner.Skipped.Count);
            Assert.Single(TraceWriter.ReadRun(options.RunDirectory));
        }
        finally
        {
            if (Directory.Exists(results))
            {
                Directory.Delete(results, recursive: true);
            }
        }
    }

    [Fact]
    public async Task A_run_within_budget_writes_every_trace_and_no_stop()
    {
        string results = Path.Combine(Path.GetTempPath(), "oversight-runner-" + Guid.NewGuid().ToString("N"));
        try
        {
            var options = Options(results, new BudgetOptions { MaxCallsPerDay = 50, MaxTokensPerDay = 1_000_000, MaxCallsPerRun = 5, MaxTokensPerRun = 1_000_000 }, limit: 2);
            var runner = new ReportRunner(fixture.Host, options, ScriptedChatClient.DryRun());

            IReadOnlyList<ReportTrace> traces = await runner.RunAsync();

            Assert.Equal(2, traces.Count);
            Assert.Null(runner.StopReason);
            Assert.Empty(runner.Skipped);

            using JsonDocument manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(options.RunDirectory, "run.json")));
            Assert.Equal(JsonValueKind.Null, manifest.RootElement.GetProperty("stopped").ValueKind);
        }
        finally
        {
            if (Directory.Exists(results))
            {
                Directory.Delete(results, recursive: true);
            }
        }
    }
}
