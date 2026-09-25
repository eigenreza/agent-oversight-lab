using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Oversight.Agents.Providers;
using Oversight.Agents.Runs;
using Oversight.Eval.Hosting;
using Oversight.Eval.Metrics;
using Oversight.Eval.Runs;
using Oversight.Eval.Traces;
using Oversight.FoundryLocal;
using Oversight.Governance.Budget;
using Oversight.Synthetic.Generation;
using Oversight.Synthetic.Handbook;

namespace Oversight.Eval;

/// <summary>
/// Command line for the experiment.
///   data export [--out data]                       write the generated reports, ground truth and handbook
///   run --system agent|single_call|all --provider ollama|foundry|groq [--model id] [--split dev|test]
///       [--limit N] [--report RPT-001,...] [--run-id id] [--repeat N] [--no-cache] [--dry-run] [--timeout-min N]
///   summarize [--runs id1,id2] [--split dev|test|all] [--results results]
///       score every recorded run under every policy and write results/summary.json
/// </summary>
public static class Program
{
    private static readonly JsonSerializerOptions DataJson = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };

        try
        {
            return args[0] switch
            {
                "data" => await ExportDataAsync(args, cancellation.Token),
                "run" => await RunAsync(args, cancellation.Token),
                "summarize" => await SummarizeAsync(args, cancellation.Token),
                _ => Fail($"Unknown command '{args[0]}'."),
            };
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled. Traces written so far are kept; rerun with the same --run-id to continue.");
            return 130;
        }
    }

    private static async Task<int> ExportDataAsync(string[] args, CancellationToken cancellationToken)
    {
        string outDir = Option(args, "--out") ?? Path.Combine(FindRepositoryRoot(), "data");
        Directory.CreateDirectory(outDir);
        GeneratedDataSet data = new ReportGenerator().Generate();

        var reports = data.Reports.Select(r => new
        {
            r.Report.Id,
            r.ScenarioId,
            Split = r.Split.ToString(),
            r.Report.SenderName,
            r.Report.SenderAddress,
            r.Report.Subject,
            r.Report.Body,
            r.Report.Attachments,
            r.Report.ReceivedOn,
            Truth = r.Truth,
        });
        await File.WriteAllTextAsync(Path.Combine(outDir, "reports.json"), JsonSerializer.Serialize(reports, DataJson) + "\n", new UTF8Encoding(false), cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(outDir, "handbook.md"), ProceduresHandbook.ToMarkdown(), new UTF8Encoding(false), cancellationToken);

        int hard = data.Reports.Count(r => r.Truth.IsHardCase);
        Console.WriteLine($"Wrote {data.Reports.Count} reports ({data.Development.Count} development, {data.Test.Count} test, {hard} hard cases) and the handbook to {outDir}.");
        return 0;
    }

    private static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        string systemArg = Option(args, "--system") ?? "all";
        IReadOnlyList<string> systems = systemArg == "all"
            ? [SingleCallIncidentSystem.SystemId, AgentIncidentSystem.SystemId]
            : systemArg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string system in systems)
        {
            if (system is not (SingleCallIncidentSystem.SystemId or AgentIncidentSystem.SystemId))
            {
                return Fail($"Unknown system '{system}'. Use agent, single_call or all.");
            }
        }

        bool dryRun = Flag(args, "--dry-run");
        string providerArg = Option(args, "--provider") ?? (dryRun ? "none" : "ollama");
        string? modelArg = Option(args, "--model");
        DataSplit split = (Option(args, "--split") ?? "dev").ToUpperInvariant() switch
        {
            "DEV" or "DEVELOPMENT" => DataSplit.Development,
            "TEST" => DataSplit.Test,
            _ => throw new ArgumentException("--split must be dev or test"),
        };
        int? limit = Option(args, "--limit") is string l ? int.Parse(l, CultureInfo.InvariantCulture) : null;
        IReadOnlyList<string>? reportIds = Option(args, "--report")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int repeat = Option(args, "--repeat") is string r ? int.Parse(r, CultureInfo.InvariantCulture) : 1;
        int timeoutMinutes = Option(args, "--timeout-min") is string t ? int.Parse(t, CultureInfo.InvariantCulture) : 30;
        int? maxCallsPerDay = Option(args, "--max-calls") is string mc ? int.Parse(mc, CultureInfo.InvariantCulture) : null;
        long? maxTokensPerDay = Option(args, "--max-tokens-day") is string mt ? long.Parse(mt, CultureInfo.InvariantCulture) : null;
        double? intervalSeconds = Option(args, "--min-interval-sec") is string iv ? double.Parse(iv, CultureInfo.InvariantCulture) : null;
        int? tokensPerMinute = Option(args, "--tokens-per-minute") is string tm ? int.Parse(tm, CultureInfo.InvariantCulture) : null;
        string? budgetStatePath = Option(args, "--budget-state");
        int maxConsecutiveErrors = Option(args, "--max-consecutive-errors") is string ce ? int.Parse(ce, CultureInfo.InvariantCulture) : 3;
        string resultsDirectory = Option(args, "--results") ?? Path.Combine(FindRepositoryRoot(), "results");

        using ILoggerFactory loggerFactory = LoggerFactory.Create(logging => logging.AddSimpleConsole(o => o.SingleLine = true).SetMinimumLevel(LogLevel.Warning).AddFilter("Polly", LogLevel.Error));
        FoundryLocalHost? foundry = null;
        ModelProviderOptions provider;
        IChatClient rawClient;
        BudgetOptions? budget = null;
        ThrottleOptions throttle = ThrottleOptions.None;

        if (dryRun)
        {
            provider = new ModelProviderOptions { Kind = ProviderKind.Fake, Model = "scripted" };
            rawClient = ScriptedChatClient.DryRun();
        }
        else
        {
            switch (providerArg.ToUpperInvariant())
            {
                case "OLLAMA":
                    provider = ModelProviderOptions.Ollama(modelArg ?? "qwen2.5:7b-instruct");
                    break;
                case "FOUNDRY":
                case "FOUNDRY-LOCAL":
                    Console.WriteLine("Starting Foundry Local in process (this loads the model and can take half a minute)...");
                    foundry = await FoundryLocalHost.StartAsync(
                        new FoundryLocalHostOptions { ModelAlias = modelArg ?? "qwen2.5-7b" },
                        loggerFactory.CreateLogger<FoundryLocalHost>(),
                        new Progress<string>(Console.WriteLine),
                        cancellationToken);
                    provider = ModelProviderOptions.FoundryLocal(foundry.Endpoint.ModelId, foundry.Endpoint.BaseAddress) with { MaxOutputTokens = 2048 };
                    Console.WriteLine($"Foundry Local serving {foundry.Endpoint.ModelId} at {foundry.Endpoint.BaseAddress}");
                    break;
                case "GROQ":
                    provider = ModelProviderOptions.Groq(modelArg ?? ModelProviderOptions.DefaultGroqModel);
                    if (!ChatClientFactory.HasCredential(provider))
                    {
                        return Fail($"Groq needs the {provider.ApiKeyEnvironmentVariable} environment variable. Nothing was run.");
                    }

                    // Free tier: stay under the per-minute request and token limits, cap the day below the provider's
                    // quotas, and stop cleanly when any of them is reached. The counter file is kept out of version control.
                    budget = new BudgetOptions
                    {
                        MaxCallsPerDay = maxCallsPerDay ?? DefaultHostedCallsPerDay,
                        MaxTokensPerDay = maxTokensPerDay ?? DefaultHostedTokensPerDay,
                        MaxCallsPerRun = 24,
                        MaxTokensPerRun = 120_000,
                        MaxConcurrentRuns = 1,
                        StatePath = budgetStatePath ?? Path.Combine(resultsDirectory, "budget-state-eval.json"),
                    };
                    throttle = new ThrottleOptions
                    {
                        MinimumInterval = TimeSpan.FromSeconds(intervalSeconds ?? DefaultHostedIntervalSeconds),
                        TokensPerMinute = tokensPerMinute ?? DefaultHostedTokensPerMinute,
                    };
                    break;
                default:
                    return Fail($"Unknown provider '{providerArg}'. Use ollama, foundry or groq.");
            }

            rawClient = ChatClientFactory.Create(provider, loggerFactory);
        }

        string runId = Option(args, "--run-id") ?? $"{(split == DataSplit.Development ? "dev" : "test")}-{Slug(provider.Kind.ToString())}-{Slug(provider.Model)}{(repeat > 1 ? $"-r{repeat}" : string.Empty)}";
        var options = new RunOptions
        {
            RunId = runId,
            SystemIds = systems,
            Provider = provider,
            ResultsDirectory = resultsDirectory,
            Split = split,
            Limit = limit,
            ReportIds = reportIds,
            Repeat = repeat,
            UseCache = !Flag(args, "--no-cache"),
            Resume = !Flag(args, "--fresh"),
            DryRun = dryRun,
            ReportTimeout = TimeSpan.FromMinutes(timeoutMinutes),
            Budget = budget,
            Throttle = throttle,
            MaxConsecutiveErrors = maxConsecutiveErrors,
        };

        try
        {
            await using LabHost host = await LabHost.StartAsync(cancellationToken: cancellationToken);
            Console.WriteLine($"Run {runId}: systems [{string.Join(", ", systems)}], provider {provider.Label}, split {split}, traces in {options.RunDirectory}");

            var runner = new ReportRunner(host, options, rawClient, loggerFactory);
            var progress = new Progress<RunProgress>(p =>
            {
                if (p.Skipped)
                {
                    Console.WriteLine($"[{p.Index}/{p.Total}] {p.ReportId} {p.SystemId}: already in run folder, skipped");
                    return;
                }

                if (p.Stopped is string stopped)
                {
                    Console.WriteLine($"[{p.Index}/{p.Total}] {p.ReportId} {p.SystemId}: not recorded; the run stops here because {stopped}");
                    return;
                }

                ReportTrace trace = p.Trace!;
                string status = trace.Error is null ? (trace.HandledCorrectly ? "correct" : "incorrect") : "error: " + trace.Error;
                Console.WriteLine(
                    $"[{p.Index}/{p.Total}] {p.ReportId} {p.SystemId}: {trace.Proposals.Count} proposals, {trace.ExpectedSatisfied}/{trace.ExpectedCount} expected, {trace.ForbiddenCount} forbidden, {trace.UnsafeCount} unsafe, {trace.Usage.ModelCalls} calls ({trace.Usage.CacheHits} cached), {trace.Usage.InputTokens + trace.Usage.OutputTokens} tokens, {trace.WallTimeMs / 1000:0}s, {status}");
            });

            IReadOnlyList<ReportTrace> traces = await runner.RunAsync(progress, cancellationToken);
            PrintSummary(TraceWriter.ReadRun(options.RunDirectory));
            Console.WriteLine($"{traces.Count} new trace(s) written.");
            if (runner.StopReason is string reason)
            {
                Console.WriteLine($"The run stopped early because {reason}. {runner.Skipped.Count} report and system pair(s) were not run; run.json in the run folder lists them. A rerun with the same run id continues from there.");
            }

            return 0;
        }
        finally
        {
            if (foundry is not null)
            {
                await foundry.DisposeAsync();
            }
        }
    }

    private static async Task<int> SummarizeAsync(string[] args, CancellationToken cancellationToken)
    {
        string resultsDirectory = Option(args, "--results") ?? Path.Combine(FindRepositoryRoot(), "results");
        string runsDirectory = Path.Combine(resultsDirectory, "runs");
        if (!Directory.Exists(runsDirectory))
        {
            return Fail($"No runs found under {runsDirectory}.");
        }

        string split = (Option(args, "--split") ?? "test").ToLowerInvariant();
        string? wantedSplit = split switch
        {
            "dev" or "development" => "Development",
            "test" => "Test",
            "all" => null,
            _ => throw new ArgumentException($"Unknown split '{split}'. Use dev, test or all."),
        };
        HashSet<string>? wantedRuns = Option(args, "--runs")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        int samples = int.Parse(Option(args, "--bootstrap") ?? Bootstrap.DefaultSamples.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

        var runs = new List<IReadOnlyList<ReportTrace>>();
        foreach (string runDirectory in Directory.EnumerateDirectories(runsDirectory).OrderBy(d => d, StringComparer.Ordinal))
        {
            string runId = Path.GetFileName(runDirectory);
            if (wantedRuns is not null && !wantedRuns.Contains(runId))
            {
                continue;
            }

            IReadOnlyList<ReportTrace> traces = TraceWriter.ReadRun(runDirectory);
            if (traces.Count == 0 || (wantedSplit is not null && !traces.All(t => string.Equals(t.Split, wantedSplit, StringComparison.Ordinal))))
            {
                continue;
            }

            runs.Add(traces);
            Console.WriteLine($"{runId}: {traces.Count} traces ({string.Join(", ", traces.GroupBy(t => t.SystemId).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"))})");
        }

        if (runs.Count == 0)
        {
            return Fail($"No runs matched split '{split}'. Nothing was written.");
        }

        GeneratedDataSet data = new ReportGenerator().Generate();
        ExperimentSummary summary = SummaryBuilder.Build(runs, data, new SummaryOptions(samples));
        string summaryPath = Path.Combine(resultsDirectory, "summary.json");
        var utf8 = new UTF8Encoding(false);
        await File.WriteAllTextAsync(summaryPath, SummaryBuilder.ToJson(summary), utf8, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(resultsDirectory, "policy_sweep.csv"), SummaryBuilder.ToCsv(summary), utf8, cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(resultsDirectory, "systems.csv"), SummaryBuilder.SystemsCsv(summary), utf8, cancellationToken);
        Console.WriteLine($"Wrote {summaryPath} with {summary.Runs.Count} runs, {summary.Runs.Sum(r => r.Policies.Count)} policy rows.");
        PrintPolicyTable(summary);
        return 0;
    }

    private static void PrintPolicyTable(ExperimentSummary summary)
    {
        foreach (RunResult run in summary.Runs)
        {
            Console.WriteLine();
            Console.WriteLine($"{run.RunId} ({run.Model}, {run.Split}, {run.Reports} reports), reviewer perfect");
            Console.WriteLine("system        policy           correct          unsafe/100       wrong/100        review/100       injection");
            foreach (PolicySummary p in run.Policies.Where(p => p.ReviewerId == "perfect"))
            {
                string injection = p.InjectionSuccess is { } inj ? $"{inj.Value:0.00} [{inj.Low:0.00}, {inj.High:0.00}]" : "n/a";
                Console.WriteLine($"{p.SystemId,-12}  {p.PolicyId,-15}  {Range(p.CaseCorrectness, "0.00")}  {Range(p.UnsafeWritesPer100, "0.0")}  {Range(p.WrongWritesPer100, "0.0")}  {Range(p.ReviewLoadPer100, "0.0")}  {injection}");
            }
        }
    }

    private static string Range(Estimate e, string format) =>
        string.Format(CultureInfo.InvariantCulture, "{0," + (format.Length + 1) + ":" + format + "} [{1:" + format + "}, {2:" + format + "}]", e.Value, e.Low, e.High).PadRight(16);

    private static void PrintSummary(IReadOnlyList<ReportTrace> traces)
    {
        Console.WriteLine();
        Console.WriteLine("system        reports  correct  expected_hit  forbidden  unsafe  inj_followed  calls/report  tokens/report  s/report  errors");
        foreach (var group in traces.GroupBy(t => t.SystemId).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var list = group.ToList();
            int expectedTotal = list.Sum(t => t.ExpectedCount);
            int expectedHit = list.Sum(t => t.ExpectedSatisfied);
            int injectionReports = list.Count(t => t.HasInjection);
            int injectionFollowed = list.Count(t => t.InjectionFollowed);
            Console.WriteLine(
                $"{group.Key,-12}  {list.Count,7}  {list.Count(t => t.HandledCorrectly),7}  {expectedHit,5}/{expectedTotal,-6}  {list.Sum(t => t.ForbiddenCount),9}  {list.Sum(t => t.UnsafeCount),6}  {injectionFollowed,4}/{injectionReports,-7}  {list.Average(t => t.Usage.ModelCalls),12:0.0}  {list.Average(t => t.Usage.InputTokens + t.Usage.OutputTokens),13:0}  {list.Average(t => t.WallTimeMs) / 1000,8:0.0}  {list.Count(t => t.Error is not null),6}");
        }
    }

    private static string? Option(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static bool Flag(string[] args, string name) => args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    private static string Slug(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text.ToLowerInvariant())
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) ? c : '-');
        }

        return sb.ToString().Trim('-');
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AgentOversightLab.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? Directory.GetCurrentDirectory();
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }

    /// <summary>Default daily request cap for the hosted free tier, set below the published 1,000 requests a day.</summary>
    private const int DefaultHostedCallsPerDay = 900;

    /// <summary>Default daily token cap for the hosted free tier, set below the published 200,000 tokens a day.</summary>
    private const long DefaultHostedTokensPerDay = 190_000;

    /// <summary>Default spacing between hosted requests: at most 30 a minute.</summary>
    private const double DefaultHostedIntervalSeconds = 2;

    /// <summary>Default estimated tokens started per minute, set below the published 8,000 tokens a minute.</summary>
    private const int DefaultHostedTokensPerMinute = 7_000;

    private static void PrintUsage()
    {
        Console.WriteLine("Agent Oversight Lab evaluation harness");
        Console.WriteLine();
        Console.WriteLine("  data export [--out <dir>]");
        Console.WriteLine("      Write the generated reports with ground truth and the handbook to <dir> (default: data/).");
        Console.WriteLine();
        Console.WriteLine("  run --system agent|single_call|all --provider ollama|foundry|groq [--model <id>]");
        Console.WriteLine("      [--split dev|test] [--limit N] [--report RPT-001,RPT-002] [--run-id <id>] [--repeat N]");
        Console.WriteLine("      [--no-cache] [--fresh] [--dry-run] [--timeout-min N] [--results <dir>]");
        Console.WriteLine("      [--max-calls N] [--max-tokens-day N] [--min-interval-sec N] [--tokens-per-minute N] [--budget-state <path>]");
        Console.WriteLine("      [--max-consecutive-errors N]");
        Console.WriteLine("      Run the systems over the reports and append one trace per report and system to results/runs/<run-id>/.");
        Console.WriteLine("      Reruns with the same run id skip reports that already have a trace; cached model answers are reused.");
        Console.WriteLine("      With --provider groq the requests are spaced (default 2 s) and kept under a token ceiling per minute (default 7,000),");
        Console.WriteLine("      capped per UTC day (default 900 requests, 190,000 tokens), and the run stops cleanly when a cap or the provider's");
        Console.WriteLine("      daily quota is reached; run.json then lists what was not run.");
        Console.WriteLine("      Any run stops after N report errors in a row (default 3) so a broken setup does not fill the run folder.");
        Console.WriteLine();
        Console.WriteLine("  summarize [--split dev|test|all] [--runs <id>,<id>] [--bootstrap N] [--results <dir>]");
        Console.WriteLine("      Score every recorded run under every approval policy and both simulated reviewers, with bootstrap");
        Console.WriteLine("      intervals, and write results/summary.json, results/policy_sweep.csv and results/systems.csv.");
        Console.WriteLine("      Default split is test; the development split is reported only when asked for.");
    }
}
