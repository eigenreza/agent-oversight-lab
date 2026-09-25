using Oversight.Agents.Providers;
using Oversight.Governance.Budget;
using Oversight.Synthetic.Generation;

namespace Oversight.Eval.Runs;

/// <summary>Everything that defines one evaluation run. The run id names the folder under results/runs.</summary>
public sealed record RunOptions
{
    public required string RunId { get; init; }

    public required IReadOnlyList<string> SystemIds { get; init; }

    public required ModelProviderOptions Provider { get; init; }

    public required string ResultsDirectory { get; init; }

    public DataSplit Split { get; init; } = DataSplit.Development;

    /// <summary>Run at most this many reports from the split, in catalog order.</summary>
    public int? Limit { get; init; }

    /// <summary>Run only these report ids.</summary>
    public IReadOnlyList<string>? ReportIds { get; init; }

    /// <summary>Repeat number. Repeats above 1 bypass cached answers so the model is actually asked again.</summary>
    public int Repeat { get; init; } = 1;

    public bool UseCache { get; init; } = true;

    /// <summary>Skip existing (report, system) traces in the run folder so an interrupted run can continue.</summary>
    public bool Resume { get; init; } = true;

    /// <summary>Use a scripted stand-in for the model to exercise the pipeline without any inference.</summary>
    public bool DryRun { get; init; }

    public int Seed { get; init; } = ReportGenerator.DefaultSeed;

    public TimeSpan ReportTimeout { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Budget for a hosted provider: daily and per-run caps checked before every call. Null, the default
    /// for a local model server, applies no cap. When the daily cap is reached the run stops and records
    /// what it did not reach; nothing waits for the day to roll over.
    /// </summary>
    public BudgetOptions? Budget { get; init; }

    /// <summary>Per-minute limits to stay under: a minimum interval between calls and a token ceiling per window. Inactive by default.</summary>
    public ThrottleOptions Throttle { get; init; } = ThrottleOptions.None;

    /// <summary>
    /// Report runs that may end in an error back to back before the run stops. A provider or a setup that
    /// fails every time should not fill the run folder with error traces. Zero disables the check.
    /// </summary>
    public int MaxConsecutiveErrors { get; init; } = 3;

    public string CacheDirectory => Path.Combine(ResultsDirectory, "cache");

    public string RunDirectory => Path.Combine(ResultsDirectory, "runs", RunId);
}
