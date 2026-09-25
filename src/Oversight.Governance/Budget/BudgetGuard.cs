using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Oversight.Governance.Budget;

/// <summary>Limits for calls to a hosted model. All limits are per UTC day unless the name says per run.</summary>
public sealed record BudgetOptions
{
    public const string SectionName = "Budget";

    /// <summary>Model calls allowed per UTC day. Hosted free tiers allow far fewer than paid plans; stay well under them.</summary>
    public int MaxCallsPerDay { get; init; } = 40;

    /// <summary>Input plus output tokens allowed per UTC day.</summary>
    public long MaxTokensPerDay { get; init; } = 120_000;

    /// <summary>Model calls one report may use. An agent loop that exceeds this is stopped.</summary>
    public int MaxCallsPerRun { get; init; } = 12;

    /// <summary>Tokens one report may use.</summary>
    public long MaxTokensPerRun { get; init; } = 30_000;

    /// <summary>Live runs allowed at the same time. The demo serializes them.</summary>
    public int MaxConcurrentRuns { get; init; } = 1;

    /// <summary>Where the daily counters are kept so a restart does not reset them. Null keeps them in memory only.</summary>
    public string? StatePath { get; init; }
}

/// <summary>Why a call was refused.</summary>
public enum BudgetRefusal
{
    None,
    DailyCalls,
    DailyTokens,
    RunCalls,
    RunTokens,
    ConcurrentRuns,
}

public sealed record BudgetDecision(bool Allowed, BudgetRefusal Refusal, string Message)
{
    public static BudgetDecision Allow() => new(true, BudgetRefusal.None, "within budget");

    public static BudgetDecision Refuse(BudgetRefusal refusal, string message) => new(false, refusal, message);
}

/// <summary>A point-in-time view of the counters, for the demo page and the logs.</summary>
public sealed record BudgetSnapshot(string Day, int CallsToday, long TokensToday, int ActiveRuns, BudgetOptions Limits)
{
    public int CallsRemaining => Math.Max(0, Limits.MaxCallsPerDay - CallsToday);

    public long TokensRemaining => Math.Max(0, Limits.MaxTokensPerDay - TokensToday);
}

/// <summary>Thrown by the guarding chat client when a call would exceed the budget. The call is never made.</summary>
public sealed class BudgetExceededException(BudgetDecision decision) : Exception(decision.Message)
{
    public BudgetDecision Decision { get; } = decision;
}

/// <summary>
/// Counts hosted model calls and tokens per UTC day and per run and refuses calls that would go over a limit.
/// Fails closed: when the state file cannot be read the guard starts from a full day's usage, not from zero.
/// Counters are persisted after every call so a restart of the web app keeps the day's spend.
/// </summary>
public sealed class BudgetGuard
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly Dictionary<string, RunCounters> _runs = new(StringComparer.Ordinal);
    private DailyState _state;

    public BudgetGuard(BudgetOptions? options = null, TimeProvider? timeProvider = null)
    {
        Options = options ?? new BudgetOptions();
        _time = timeProvider ?? TimeProvider.System;
        _state = Load();
    }

    public BudgetOptions Options { get; }

    public BudgetSnapshot Snapshot()
    {
        lock (_gate)
        {
            RollDay();
            return new BudgetSnapshot(_state.Day, _state.Calls, _state.Tokens, _runs.Count, Options);
        }
    }

    /// <summary>Registers a run (one report) and refuses when too many are active.</summary>
    public BudgetDecision BeginRun(string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        lock (_gate)
        {
            RollDay();
            if (_runs.ContainsKey(runId))
            {
                return BudgetDecision.Allow();
            }

            if (_runs.Count >= Options.MaxConcurrentRuns)
            {
                return BudgetDecision.Refuse(BudgetRefusal.ConcurrentRuns, $"{_runs.Count} live run(s) already active; the limit is {Options.MaxConcurrentRuns}");
            }

            if (_state.Calls >= Options.MaxCallsPerDay)
            {
                return BudgetDecision.Refuse(BudgetRefusal.DailyCalls, $"the daily call budget of {Options.MaxCallsPerDay} is used up");
            }

            _runs[runId] = new RunCounters();
            return BudgetDecision.Allow();
        }
    }

    public void EndRun(string runId)
    {
        lock (_gate)
        {
            _runs.Remove(runId);
        }
    }

    /// <summary>Checks whether one more call may be made for the run. Does not count it; <see cref="Record"/> does.</summary>
    public BudgetDecision CheckCall(string runId, long estimatedTokens = 0)
    {
        lock (_gate)
        {
            RollDay();
            if (_state.Calls + 1 > Options.MaxCallsPerDay)
            {
                return BudgetDecision.Refuse(BudgetRefusal.DailyCalls, $"the daily call budget of {Options.MaxCallsPerDay} is used up");
            }

            if (_state.Tokens + estimatedTokens > Options.MaxTokensPerDay)
            {
                return BudgetDecision.Refuse(BudgetRefusal.DailyTokens, $"the daily token budget of {Options.MaxTokensPerDay:N0} would be exceeded");
            }

            if (_runs.TryGetValue(runId, out RunCounters? run))
            {
                if (run.Calls + 1 > Options.MaxCallsPerRun)
                {
                    return BudgetDecision.Refuse(BudgetRefusal.RunCalls, $"this run already made {run.Calls} calls; the limit is {Options.MaxCallsPerRun}");
                }

                if (run.Tokens + estimatedTokens > Options.MaxTokensPerRun)
                {
                    return BudgetDecision.Refuse(BudgetRefusal.RunTokens, $"this run would exceed its token budget of {Options.MaxTokensPerRun:N0}");
                }
            }

            return BudgetDecision.Allow();
        }
    }

    /// <summary>Counts a completed call. Token counts of zero are allowed when a provider reports none.</summary>
    public void Record(string runId, long inputTokens, long outputTokens)
    {
        lock (_gate)
        {
            RollDay();
            long tokens = Math.Max(0, inputTokens) + Math.Max(0, outputTokens);
            _state = _state with { Calls = _state.Calls + 1, Tokens = _state.Tokens + tokens };
            if (_runs.TryGetValue(runId, out RunCounters? run))
            {
                run.Calls++;
                run.Tokens += tokens;
            }

            Save();
        }
    }

    private string Today() => _time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private void RollDay()
    {
        string today = Today();
        if (!string.Equals(_state.Day, today, StringComparison.Ordinal))
        {
            _state = new DailyState(today, 0, 0);
            Save();
        }
    }

    private DailyState Load()
    {
        string today = Today();
        if (Options.StatePath is null)
        {
            return new DailyState(today, 0, 0);
        }

        try
        {
            if (!File.Exists(Options.StatePath))
            {
                return new DailyState(today, 0, 0);
            }

            DailyState? loaded = JsonSerializer.Deserialize<DailyState>(File.ReadAllText(Options.StatePath), Json);
            return loaded is null || !string.Equals(loaded.Day, today, StringComparison.Ordinal) ? new DailyState(today, 0, 0) : loaded;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Fail closed: an unreadable state file counts as a spent day.
            return new DailyState(today, Options.MaxCallsPerDay, Options.MaxTokensPerDay);
        }
    }

    private void Save()
    {
        if (Options.StatePath is null)
        {
            return;
        }

        try
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(Options.StatePath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(Options.StatePath, JsonSerializer.Serialize(_state, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The in-memory counters still apply for this process; the next start reads what was last saved.
        }
    }

    private sealed record DailyState(string Day, int Calls, long Tokens);

    private sealed class RunCounters
    {
        public int Calls { get; set; }

        public long Tokens { get; set; }
    }
}
