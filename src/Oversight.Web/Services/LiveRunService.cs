using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Oversight.Agents.Providers;
using Oversight.Domain.Reports;
using Oversight.Eval.Hosting;
using Oversight.Governance.Audit;
using Oversight.Governance.Budget;
using Oversight.Synthetic.Company;
using Oversight.Workflow;

namespace Oversight.Web.Services;

public sealed record LiveRunResult(bool Started, IntakeRunState? State, string? Refusal)
{
    public static LiveRunResult Refused(string reason) => new(false, null, reason);
}

/// <summary>
/// Runs one report through the real workflow against a hosted model, within the budget guard. Live mode is
/// available only when a token is configured; every refusal is a plain message and the page falls back to replay.
/// </summary>
public sealed class LiveRunService : IAsyncDisposable
{
    private readonly DemoOptions _options;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<LiveRunService> _logger;
    private readonly ModelProviderOptions _provider;
    private readonly BudgetGuard? _guard;
    private readonly AuditLog _audit = new();
    private readonly SemaphoreSlim _slot = new(1, 1);
    private readonly SemaphoreSlim _startup = new(1, 1);
    private readonly ConcurrentDictionary<string, (DateOnly Day, int Count)> _visitors = new(StringComparer.Ordinal);
    private LabHost? _host;
    private IntakeWorkflowHost? _workflows;

    public LiveRunService(IOptions<DemoOptions> options, IHostEnvironment environment, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        _options = options.Value;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<LiveRunService>();
        _provider = ModelProviderOptions.Groq(_options.LiveModel);

        string statePath = _options.BudgetStatePath ?? Path.Combine(environment.ContentRootPath, "budget-state.json");
        try
        {
            string? directory = Path.GetDirectoryName(Path.GetFullPath(statePath));
            if (directory is not null)
            {
                Directory.CreateDirectory(directory);
            }

            _guard = new BudgetGuard(new BudgetOptions
            {
                StatePath = statePath,
                MaxCallsPerDay = _options.MaxLiveCallsPerDay,
                MaxTokensPerDay = _options.MaxLiveTokensPerDay,
                MaxCallsPerRun = _options.MaxLiveCallsPerRun,
                MaxTokensPerRun = _options.MaxLiveTokensPerRun,
                MaxConcurrentRuns = 1,
            });
            _ = _guard.Snapshot();
            BudgetReady = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The budget state file is not usable; live mode is off.");
            BudgetReady = false;
        }

        HasToken = ChatClientFactory.HasCredential(_provider);
    }

    public bool HasToken { get; }

    public bool BudgetReady { get; }

    /// <summary>Live mode fails closed: no token or no writable budget file means replay only.</summary>
    public bool IsAvailable => HasToken && BudgetReady;

    public string Model => _provider.Model;

    public BudgetSnapshot? Budget => _guard?.Snapshot();

    public IReadOnlyList<AuditEvent> AuditFor(string reportId) => _audit.Events.Where(e => e.ReportId == reportId).ToList();

    public static string VisitorKey(string? remoteAddress)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(remoteAddress ?? "unknown"));
        return Convert.ToHexString(hash)[..16];
    }

    public async Task<LiveRunResult> StartAsync(IncidentReport report, string systemId, string policyId, string visitorKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!IsAvailable)
        {
            return LiveRunResult.Refused("Live mode is off: no model token is configured on this deployment.");
        }

        if (!TryCountVisitor(visitorKey))
        {
            return LiveRunResult.Refused($"You have used today's {_options.MaxLiveRunsPerVisitorPerDay} live runs for this connection. The replay works without limit.");
        }

        if (!await _slot.WaitAsync(0, cancellationToken))
        {
            return LiveRunResult.Refused("Another live run is in progress. There is one slot, so please try again in a minute.");
        }

        try
        {
            IntakeWorkflowHost workflows = await EnsureStartedAsync(cancellationToken);
            _guard!.BeginRun(report.Id);
            try
            {
                IntakeRunState state = await workflows.StartAsync(report, systemId, policyId, cancellationToken: cancellationToken);
                return Interpret(state);
            }
            finally
            {
                _guard.EndRun(report.Id);
            }
        }
        catch (BudgetExceededException ex)
        {
            return LiveRunResult.Refused(ex.Message);
        }
        finally
        {
            _slot.Release();
        }
    }

    public async Task<LiveRunResult> RespondAsync(string runId, ApprovalResponse response, CancellationToken cancellationToken)
    {
        if (_workflows is null)
        {
            return LiveRunResult.Refused("There is no live run to answer.");
        }

        IntakeRunState state = await _workflows.RespondAsync(runId, response, cancellationToken);
        return Interpret(state);
    }

    public async ValueTask DisposeAsync()
    {
        if (_workflows is not null)
        {
            await _workflows.DisposeAsync();
        }

        if (_host is not null)
        {
            await _host.DisposeAsync();
        }

        _slot.Dispose();
        _startup.Dispose();
    }

    private static LiveRunResult Interpret(IntakeRunState state)
    {
        if (state.Status == IntakeRunStatus.Failed && state.Error is not null &&
            (state.Error.Contains("429", StringComparison.Ordinal) || state.Error.Contains("rate limit", StringComparison.OrdinalIgnoreCase) || state.Error.Contains("budget", StringComparison.OrdinalIgnoreCase)))
        {
            return LiveRunResult.Refused("The hosted model refused the call (rate limit or budget). Nothing waits for a quota to refill; the replay below shows the recorded run instead.");
        }

        if (state.Status == IntakeRunStatus.Failed && state.Error is not null &&
            (state.Error.Contains(nameof(Polly.CircuitBreaker.BrokenCircuitException), StringComparison.Ordinal) || state.Error.Contains("circuit", StringComparison.OrdinalIgnoreCase)))
        {
            return LiveRunResult.Refused("The hosted model has failed repeatedly in the last minute, so live calls are paused for a short while. The replay below shows the recorded run instead.");
        }

        return new LiveRunResult(true, state, null);
    }

    private bool TryCountVisitor(string visitorKey)
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        bool allowed = true;
        _visitors.AddOrUpdate(
            visitorKey,
            _ => (today, 1),
            (_, current) =>
            {
                int count = current.Day == today ? current.Count + 1 : 1;
                allowed = count <= _options.MaxLiveRunsPerVisitorPerDay;
                return (today, allowed ? count : current.Count);
            });
        return allowed;
    }

    private async Task<IntakeWorkflowHost> EnsureStartedAsync(CancellationToken cancellationToken)
    {
        if (_workflows is not null)
        {
            return _workflows;
        }

        await _startup.WaitAsync(cancellationToken);
        try
        {
            if (_workflows is not null)
            {
                return _workflows;
            }

            _host = await LabHost.StartAsync(LabHostOptions.FromEnvironment(), cancellationToken);
            // Same spacing as the harness's hosted runs: requests at least two seconds apart and the tokens started in any
            // minute under the free tier's per-minute limit, so a live agent run waits instead of collecting 429s.
            IChatClient providerClient = new ThrottlingChatClient(
                ChatClientFactory.Create(_provider, _loggerFactory),
                new ThrottleOptions { MinimumInterval = TimeSpan.FromSeconds(2), TokensPerMinute = _options.LiveTokensPerMinute });
            var services = new WorkflowServices
            {
                Systems = _host.CreateSystemsClient(),
                McpEndpoint = _host.McpEndpoint,
                Sessions = _host.Sessions,
                ChatClientFactory = runId => new BudgetGuardChatClient(providerClient, _guard!, runId),
                Audit = _audit,
                KnownSiteIds = CompanyData.Default.Sites.Select(s => s.Id).ToHashSet(StringComparer.Ordinal),
                LoggerFactory = _loggerFactory,
                ProposalTimeout = TimeSpan.FromMinutes(10),
            };
            string checkpoints = Path.Combine(Path.GetTempPath(), "oversight-live-checkpoints");
            Directory.CreateDirectory(checkpoints);
            _workflows = new IntakeWorkflowHost(services, checkpoints);
            _logger.LogInformation("Live mode started against {Model}", _provider.Model);
            return _workflows;
        }
        finally
        {
            _startup.Release();
        }
    }
}
