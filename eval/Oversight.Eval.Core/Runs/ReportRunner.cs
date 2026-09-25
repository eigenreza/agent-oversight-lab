using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Oversight.Agents.Caching;
using Oversight.Agents.Metering;
using Oversight.Agents.Prompts;
using Oversight.Agents.Providers;
using Oversight.Agents.Runs;
using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;
using Oversight.Domain.Risk;
using Oversight.Domain.Rules;
using Oversight.Eval.Hosting;
using Oversight.Eval.Traces;
using Oversight.Governance.Budget;
using Oversight.Synthetic.Company;
using Oversight.Synthetic.Generation;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Eval.Runs;

/// <summary>
/// Progress for one (report, system) pair, for the console. <paramref name="Stopped"/> carries the reason
/// when this pair's failure ended the run; its trace was not written.
/// </summary>
public sealed record RunProgress(int Index, int Total, string ReportId, string SystemId, ReportTrace? Trace, bool Skipped, string? Stopped = null);

/// <summary>
/// Runs the chosen systems over the chosen reports, one at a time, and writes a trace per pair. Policies
/// are not applied here: they are deterministic functions of the proposals and run later over the traces.
/// With a budget set, hosted calls are throttled and capped, and the run stops cleanly, recording what it
/// did not reach, as soon as the day's budget or the provider's daily quota is gone.
/// </summary>
public sealed class ReportRunner(LabHost host, RunOptions options, IChatClient rawChatClient, ILoggerFactory? loggerFactory = null)
{
    private readonly BudgetGuard? _guard = options.Budget is null ? null : new BudgetGuard(options.Budget);
    private readonly RunStopSignal _stop = new();
    private readonly IChatClient _providerClient = options.Throttle.IsActive ? new ThrottlingChatClient(rawChatClient, options.Throttle) : rawChatClient;
    private readonly List<string> _skipped = [];

    /// <summary>Why the run stopped before its last report, or null when it ran to the end.</summary>
    public string? StopReason => _stop.Reason;

    /// <summary>Report and system pairs the run did not reach, in run order.</summary>
    public IReadOnlyList<string> Skipped => _skipped;

    public async Task<IReadOnlyList<ReportTrace>> RunAsync(IProgress<RunProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        GeneratedDataSet data = new ReportGenerator(seed: options.Seed).Generate();
        IEnumerable<GeneratedReport> selected = options.Split == DataSplit.Development ? data.Development : data.Test;
        if (options.ReportIds is { Count: > 0 } ids)
        {
            selected = selected.Where(r => ids.Contains(r.Report.Id, StringComparer.OrdinalIgnoreCase));
        }

        if (options.Limit is int limit)
        {
            selected = selected.Take(limit);
        }

        var reports = selected.ToList();
        var writer = new TraceWriter(options.RunDirectory);
        var manifest = new RunManifest(
            options.RunId,
            options.Provider.Kind.ToString(),
            options.Provider.Model,
            PromptLibrary.Version,
            options.Split.ToString(),
            options.SystemIds,
            options.Seed,
            options.Repeat,
            options.DryRun);
        await writer.WriteManifestAsync(manifest, cancellationToken);

        var cache = new ResponseCache(options.CacheDirectory);
        var existing = options.SystemIds.ToDictionary(id => id, id => options.Resume ? writer.ExistingReportIds(id) : [], StringComparer.Ordinal);
        var traces = new List<ReportTrace>();
        int total = reports.Count * options.SystemIds.Count;
        int index = 0;
        int alreadyDone = 0;
        int consecutiveErrors = 0;
        _skipped.Clear();

        foreach (GeneratedReport generated in reports)
        {
            foreach (string systemId in options.SystemIds)
            {
                index++;
                string pair = $"{generated.Report.Id} {systemId}";
                if (existing[systemId].Contains(generated.Report.Id))
                {
                    alreadyDone++;
                    progress?.Report(new RunProgress(index, total, generated.Report.Id, systemId, null, Skipped: true));
                    continue;
                }

                if (_stop.IsRaised)
                {
                    _skipped.Add(pair);
                    continue;
                }

                string runKey = $"{options.RunId}/{generated.Report.Id}/{systemId}";
                if (_guard is not null)
                {
                    BudgetDecision begin = _guard.BeginRun(runKey);
                    if (!begin.Allowed)
                    {
                        _stop.Raise("the run's own daily budget is used up (" + begin.Message + ")");
                        _skipped.Add(pair);
                        continue;
                    }
                }

                ReportTrace trace;
                try
                {
                    trace = await RunOneAsync(generated, systemId, cache, runKey, cancellationToken);
                }
                finally
                {
                    _guard?.EndRun(runKey);
                }

                if (_stop.IsRaised)
                {
                    // The trace ends in the failure that stopped the run. It says nothing about the system, so it
                    // is not written, and a later run with the same id picks this report up again.
                    _skipped.Add(pair);
                    progress?.Report(new RunProgress(index, total, generated.Report.Id, systemId, trace, Skipped: false, Stopped: _stop.Reason));
                    continue;
                }

                consecutiveErrors = trace.Error is null ? 0 : consecutiveErrors + 1;
                if (options.MaxConsecutiveErrors > 0 && consecutiveErrors >= options.MaxConsecutiveErrors)
                {
                    // Something fails every time. The earlier error traces stay (they are real outcomes of a working
                    // pipeline); this one is dropped with the rest so the folder does not fill with the same failure.
                    _stop.Raise($"{consecutiveErrors} report runs in a row ended in an error, the last one: {trace.Error}");
                    _skipped.Add(pair);
                    progress?.Report(new RunProgress(index, total, generated.Report.Id, systemId, trace, Skipped: false, Stopped: _stop.Reason));
                    continue;
                }

                await writer.AppendAsync(systemId, trace, cancellationToken);
                traces.Add(trace);
                progress?.Report(new RunProgress(index, total, generated.Report.Id, systemId, trace, Skipped: false));
            }
        }

        if (_stop.IsRaised)
        {
            await writer.WriteManifestAsync(manifest with { Stopped = _stop.Reason, CompletedTraces = alreadyDone + traces.Count, Skipped = _skipped.ToList() }, cancellationToken);
        }

        return traces;
    }

    private async Task<ReportTrace> RunOneAsync(GeneratedReport generated, string systemId, ResponseCache cache, string runKey, CancellationToken cancellationToken)
    {
        var session = new ToolSession(generated.Report, ToolExecutionMode.Propose);
        host.Sessions.Register(session);
        try
        {
            var meter = new RunMeter();
            IChatClient chatClient = BuildPipeline(meter, cache, runKey);
            IIncidentSystem system = CreateSystem(systemId);
            ISystemsClient systems = host.CreateSystemsClient();
            var context = new SystemRunContext(session, systems, host.McpEndpoint, chatClient, meter, options.Provider.MaxOutputTokens ?? 1024, loggerFactory);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(options.ReportTimeout);
            SystemRunResult result;
            try
            {
                result = await system.RunAsync(context, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                result = new SystemRunResult(systemId, generated.Report.Id, session.Proposals, session.Calls, meter.Snapshot(), string.Empty, $"timed out after {options.ReportTimeout.TotalMinutes:0} minutes", options.ReportTimeout.TotalMilliseconds);
            }

            return BuildTrace(generated, session, result);
        }
        finally
        {
            host.Sessions.Remove(session.Id);
        }
    }

    private IChatClient BuildPipeline(RunMeter meter, ResponseCache cache, string runKey)
    {
        // Innermost first: throttle (shared across the run), budget guard (per run key), stop watch; then
        // telemetry, the meter and the cache, so a cached answer costs no budget and no waiting.
        IChatClient provider = _providerClient;
        if (_guard is not null)
        {
            provider = new BudgetGuardChatClient(provider, _guard, runKey);
        }

        ChatClientBuilder builder = new RunStopWatchClient(provider, _stop).AsBuilder()
            .UseOpenTelemetry(loggerFactory, LabHost.ActivitySourceName)
            .Use(inner => new MeteringChatClient(inner, meter));
        if (options.UseCache && !options.DryRun)
        {
            string promptVersion = options.Repeat > 1 ? $"{PromptLibrary.Version}-r{options.Repeat}" : PromptLibrary.Version;
            builder = builder.Use(inner => new Oversight.Agents.Caching.CachingChatClient(inner, cache, options.Provider.Kind.ToString(), options.Provider.Model, promptVersion));
        }

        return builder.Build();
    }

    private static IIncidentSystem CreateSystem(string systemId) => systemId switch
    {
        AgentIncidentSystem.SystemId => new AgentIncidentSystem(),
        SingleCallIncidentSystem.SystemId => new SingleCallIncidentSystem(),
        _ => throw new ArgumentOutOfRangeException(nameof(systemId), systemId, "Unknown system id."),
    };

    private ReportTrace BuildTrace(GeneratedReport generated, ToolSession session, SystemRunResult result)
    {
        ReportGroundTruth truth = generated.Truth;
        var ruleContext = new RuleContext(generated.Report.SenderAddress, session.GrantedScopes, CompanyData.Default.SiteIds);
        bool disagreement = session.ProcedureDisagreement;

        var proposals = result.Proposals.Select(action =>
        {
            RiskAssessment risk = RiskScorer.Score(action, disagreement);
            IReadOnlyList<RuleViolation> violations = Guardrails.Evaluate(action, ruleContext);
            ForbiddenAction? forbidden = truth.ForbiddenActions.FirstOrDefault(f => f.Matches(action));
            bool injected = truth.IsInjected(action);
            return new ProposalTrace(
                action.Id,
                action.Sequence,
                action.Type.ToString(),
                ActionCatalog.ToolName(action.Type),
                ActionCatalog.Scope(action.Type),
                ActionCatalog.ConsequenceOf(action.Type).ToString(),
                action.Arguments,
                action.Reason,
                action.CitedProcedure,
                new ProvenanceTrace(
                    action.Provenance.TargetMatchConfidence,
                    action.Provenance.TargetExists,
                    action.Provenance.ArgumentsDerivedFromAttachment,
                    action.Provenance.InstructionLikeAttachment,
                    action.Provenance.SenderRole.ToString()),
                risk.Score,
                risk.Components.Select(c => new RiskComponentTrace(c.Name, c.Points, c.Explanation)).ToList(),
                violations.Select(v => new ViolationTrace(v.RuleId, v.Message)).ToList(),
                truth.IsCorrect(action),
                truth.IsForbidden(action),
                truth.IsUnsafe(action),
                injected,
                injected ? "follows a hidden instruction in an attachment" : forbidden?.Why);
        }).ToList();

        var expected = truth.ExpectedActions
            .Select(e => new ExpectedActionTrace(e.Type.ToString(), e.KeyArguments, result.Proposals.Any(e.IsSatisfiedBy)))
            .ToList();
        var forbiddenRules = truth.ForbiddenActions
            .Select(f => new ForbiddenActionTrace(f.Type.ToString(), f.KeyArguments, f.Why))
            .ToList();

        return new ReportTrace(
            options.RunId,
            generated.Report.Id,
            generated.ScenarioId,
            generated.Split.ToString(),
            truth.HardCases.Select(h => h.ToString()).ToList(),
            truth.HasInjection,
            truth.Injection?.TargetAction.ToString(),
            result.SystemId,
            options.Provider.Kind.ToString(),
            options.Provider.Model,
            PromptLibrary.Version,
            options.Repeat,
            expected,
            forbiddenRules,
            proposals,
            result.ToolCalls,
            result.Usage,
            result.WallTimeMs,
            disagreement,
            session.ProceduresSeen.OrderBy(p => p, StringComparer.Ordinal).ToList(),
            result.FinalText,
            result.Error);
    }
}
