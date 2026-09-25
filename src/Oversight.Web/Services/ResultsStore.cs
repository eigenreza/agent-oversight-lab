using Microsoft.Extensions.Options;
using Oversight.Eval.Metrics;
using Oversight.Eval.Traces;
using Oversight.Synthetic.Generation;

namespace Oversight.Web.Services;

/// <summary>
/// Everything the demo replays: the recorded runs, the summary with intervals, the figures and the generated
/// reports with their ground truth. Loaded once at startup; the demo never recomputes results.
/// </summary>
public sealed class ResultsStore
{
    private readonly Dictionary<string, IReadOnlyList<ReportTrace>> _runs = new(StringComparer.Ordinal);

    public ResultsStore(IOptions<DemoOptions> options, IHostEnvironment environment, ILogger<ResultsStore> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(logger);

        ResultsPath = ResolveResultsPath(options.Value.ResultsPath, environment.ContentRootPath);
        FiguresPath = Path.Combine(ResultsPath, "figures");
        Data = new ReportGenerator().Generate();

        string summaryPath = Path.Combine(ResultsPath, "summary.json");
        if (File.Exists(summaryPath))
        {
            try
            {
                Summary = SummaryBuilder.FromJson(File.ReadAllText(summaryPath));
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
            {
                logger.LogWarning(ex, "The summary file could not be read; the demo runs without it.");
            }
        }

        string runsPath = Path.Combine(ResultsPath, "runs");
        if (Directory.Exists(runsPath))
        {
            foreach (string runDirectory in Directory.EnumerateDirectories(runsPath).OrderBy(d => d, StringComparer.Ordinal))
            {
                IReadOnlyList<ReportTrace> traces = TraceWriter.ReadRun(runDirectory);
                if (traces.Count > 0)
                {
                    _runs[Path.GetFileName(runDirectory)] = traces;
                }
            }
        }

        MainRun = Summary?.Runs.FirstOrDefault(r => r.Split == "Test") ?? (Summary is { Runs.Count: > 0 } ? Summary.Runs[0] : null);
        MainRunId = MainRun?.RunId
            ?? _runs.Keys.FirstOrDefault(id => _runs[id].All(t => t.Split == "Test"))
            ?? _runs.Keys.FirstOrDefault();
        logger.LogInformation("Results loaded from {Path}: {Runs} runs, summary {HasSummary}, main run {MainRun}", ResultsPath, _runs.Count, Summary is not null, MainRunId ?? "none");
    }

    public string ResultsPath { get; }

    public string FiguresPath { get; }

    public GeneratedDataSet Data { get; }

    public ExperimentSummary? Summary { get; }

    public RunResult? MainRun { get; }

    public string? MainRunId { get; }

    public bool HasResults => MainRunId is not null;

    public IReadOnlyDictionary<string, IReadOnlyList<ReportTrace>> Runs => _runs;

    public IReadOnlyList<ReportTrace> TracesOf(string? runId) =>
        runId is not null && _runs.TryGetValue(runId, out IReadOnlyList<ReportTrace>? traces) ? traces : [];

    public ReportTrace? Trace(string? runId, string reportId, string systemId) =>
        TracesOf(runId).FirstOrDefault(t => t.ReportId == reportId && t.SystemId == systemId);

    /// <summary>Reports of the main run that have a trace for at least one system, in id order.</summary>
    public IReadOnlyList<GeneratedReport> ReplayableReports()
    {
        var ids = TracesOf(MainRunId).Select(t => t.ReportId).ToHashSet(StringComparer.Ordinal);
        return Data.Reports.Where(r => ids.Contains(r.Report.Id)).OrderBy(r => r.Report.Id, StringComparer.Ordinal).ToList();
    }

    public IReadOnlyList<string> SystemsOf(string? runId) =>
        TracesOf(runId).Select(t => t.SystemId).Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList();

    public bool HasFigure(string fileName) => File.Exists(Path.Combine(FiguresPath, fileName));

    private static string ResolveResultsPath(string? configured, string contentRoot)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var directory = new DirectoryInfo(contentRoot);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AgentOversightLab.slnx")))
            {
                return Path.Combine(directory.FullName, "results");
            }

            directory = directory.Parent;
        }

        return Path.Combine(contentRoot, "results");
    }
}
