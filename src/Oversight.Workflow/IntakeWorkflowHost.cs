using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Oversight.Domain.Reports;
using Oversight.Governance.Budget;

namespace Oversight.Workflow;

public enum IntakeRunStatus
{
    /// <summary>The workflow halted at the approval port and waits for a person.</summary>
    PendingApproval,

    Completed,

    Failed,
}

/// <summary>What the host knows about one run after it has drained the event stream.</summary>
/// <param name="Retryable">False when the failure will not go away by trying again today, such as an exhausted model budget.</param>
public sealed record IntakeRunState(
    string RunId,
    IntakeRunStatus Status,
    ApprovalRequest? PendingApproval,
    IntakeOutcome? Outcome,
    string? Error,
    string? CheckpointId,
    bool Retryable = true);

/// <summary>
/// Runs intake workflows with checkpointing. With a directory, checkpoints are JSON files on disk and a run
/// that halted for approval can be resumed by a new process; without one they live in memory. Live runs are
/// kept so an answer within the same process continues the existing run without a reload.
/// </summary>
public sealed class IntakeWorkflowHost : IAsyncDisposable
{
    public const string ReviewerForEmptyRequests = "policy";

    private static readonly JsonSerializerOptions CheckpointJson = new(JsonSerializerDefaults.Web);

    private readonly WorkflowServices _services;
    private readonly string? _directory;
    private readonly FileSystemJsonCheckpointStore? _store;
    private readonly Dictionary<string, LiveRun> _live = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PendingRequest> _pending = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public IntakeWorkflowHost(WorkflowServices services, string? checkpointDirectory = null)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _directory = checkpointDirectory;
        if (checkpointDirectory is null)
        {
            CheckpointManager = CheckpointManager.CreateInMemory();
        }
        else
        {
            Directory.CreateDirectory(checkpointDirectory);
            _store = new FileSystemJsonCheckpointStore(new DirectoryInfo(checkpointDirectory));
            CheckpointManager = CheckpointManager.CreateJson(_store, CheckpointJson);
        }
    }

    public CheckpointManager CheckpointManager { get; }

    /// <summary>Starts a run and drains it until it halts for approval, completes or fails.</summary>
    public async Task<IntakeRunState> StartAsync(IncidentReport report, string systemId, string policyId, string? runId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        runId ??= $"{report.Id}-{systemId}-{policyId}";
        Microsoft.Agents.AI.Workflows.Workflow workflow = IntakeWorkflow.Build(_services);
        StreamingRun run = await InProcessExecution.RunStreamingAsync(workflow, new IntakeRequest(report, systemId, policyId), CheckpointManager, runId, cancellationToken);
        return await DrainAsync(runId, run, cancellationToken);
    }

    /// <summary>
    /// Answers a pending approval. Uses the live run when this process still holds it, otherwise resumes from
    /// the latest checkpoint, which is how a run survives a restart of the host.
    /// </summary>
    public async Task<IntakeRunState> RespondAsync(string runId, ApprovalResponse response, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        ArgumentNullException.ThrowIfNull(response);

        LiveRun? live;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _live.TryGetValue(runId, out live);
        }
        finally
        {
            _gate.Release();
        }

        if (live is not null)
        {
            await live.Run.SendResponseAsync(live.Request.CreateResponse(response));
            return await DrainAsync(runId, live.Run, cancellationToken);
        }

        PendingRequest pending = await LoadPendingAsync(runId, cancellationToken)
            ?? throw new InvalidOperationException($"Run '{runId}' has no pending approval request.");
        CheckpointInfo checkpoint = await CheckpointManager.GetLatestCheckpointAsync(runId, cancellationToken)
            ?? throw new InvalidOperationException($"No checkpoint exists for run '{runId}'.");

        Microsoft.Agents.AI.Workflows.Workflow workflow = IntakeWorkflow.Build(_services);
        StreamingRun run = await InProcessExecution.ResumeStreamingAsync(workflow, checkpoint, CheckpointManager, cancellationToken);
        var portInfo = new RequestPortInfo(new TypeId(typeof(ApprovalRequest)), new TypeId(typeof(ApprovalResponse)), IntakeWorkflow.ApprovalPortId);
        await run.SendResponseAsync(new ExternalResponse(portInfo, pending.RequestId, new PortableValue(response)));
        return await DrainAsync(runId, run, cancellationToken);
    }

    /// <summary>The approval request a run is waiting for, if any, including after a restart.</summary>
    public async Task<ApprovalRequest?> PendingApprovalAsync(string runId, CancellationToken cancellationToken = default) =>
        (await LoadPendingAsync(runId, cancellationToken))?.Request;

    /// <summary>True when a checkpoint and a pending request exist for the run, for example after a restart.</summary>
    public async Task<bool> CanResumeAsync(string runId, CancellationToken cancellationToken = default) =>
        await CheckpointManager.GetLatestCheckpointAsync(runId, cancellationToken) is not null
        && await LoadPendingAsync(runId, cancellationToken) is not null;

    private async Task<IntakeRunState> DrainAsync(string runId, StreamingRun run, CancellationToken cancellationToken)
    {
        ExternalRequest? pending = null;
        ApprovalRequest? approval = null;
        IntakeOutcome? outcome = null;
        Exception? failure = null;
        string? checkpointId = null;

        // The stream ends at a pending-request halt. When the request needs nobody (empty approval list) the host
        // answers it itself and watches again, so the loop runs until an outcome, a real request or a failure.
        bool answered = true;
        while (answered && outcome is null && pending is null && failure is null)
        {
            answered = false;
            await foreach (WorkflowEvent evt in run.WatchStreamAsync(blockOnPendingRequest: false, cancellationToken))
            {
                switch (evt)
                {
                    case RequestInfoEvent request when request.Request.TryGetDataAs(out ApprovalRequest? data) && data is not null:
                        if (!data.NeedsReview)
                        {
                            // Nothing to approve: the policy answered for itself and the run goes on without a person.
                            await run.SendResponseAsync(request.Request.CreateResponse(ApprovalResponse.Empty(ReviewerForEmptyRequests)));
                            answered = true;
                        }
                        else
                        {
                            pending = request.Request;
                            approval = data;
                        }

                        break;

                    case SuperStepCompletedEvent step when step.CompletionInfo?.Checkpoint is { } info:
                        checkpointId = info.CheckpointId;
                        break;

                    case WorkflowOutputEvent output when output.Is(out IntakeOutcome? result) && result is not null:
                        outcome = result;
                        break;

                    case WorkflowErrorEvent error:
                        failure = error.Exception;
                        break;

                    case ExecutorFailedEvent failed:
                        failure = failed.Data ?? new InvalidOperationException($"executor {failed.ExecutorId} failed");
                        break;
                }
            }
        }

        if (outcome is not null)
        {
            await ForgetAsync(runId, run, cancellationToken);
            return new IntakeRunState(runId, IntakeRunStatus.Completed, null, outcome, Describe(failure), checkpointId);
        }

        if (failure is not null)
        {
            await ForgetAsync(runId, run, cancellationToken);
            bool retryable = !Chain(failure).Any(e => e is BudgetExceededException);
            return new IntakeRunState(runId, IntakeRunStatus.Failed, null, null, Describe(failure), checkpointId, retryable);
        }

        if (pending is not null && approval is not null)
        {
            await _gate.WaitAsync(cancellationToken);
            try
            {
                _live[runId] = new LiveRun(run, pending);
            }
            finally
            {
                _gate.Release();
            }

            await SavePendingAsync(runId, new PendingRequest(pending.RequestId, approval), cancellationToken);
            return new IntakeRunState(runId, IntakeRunStatus.PendingApproval, approval, null, null, checkpointId);
        }

        await ForgetAsync(runId, run, cancellationToken);
        return new IntakeRunState(runId, IntakeRunStatus.Failed, null, null, "the workflow ended without an outcome or a pending request", checkpointId);
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    /// <summary>The messages of an exception and its inner exceptions, so the real cause is visible.</summary>
    private static string? Describe(Exception? exception) =>
        exception is null ? null : string.Join(" -> ", Chain(exception).Select(e => e.Message).Distinct(StringComparer.Ordinal));

    private string? PendingPath(string runId) => _directory is null ? null : Path.Combine(_directory, runId + ".pending.json");

    private async Task SavePendingAsync(string runId, PendingRequest pending, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _pending[runId] = pending;
        }
        finally
        {
            _gate.Release();
        }

        if (PendingPath(runId) is { } path)
        {
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(pending, CheckpointJson), cancellationToken);
        }
    }

    private async Task<PendingRequest?> LoadPendingAsync(string runId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_pending.TryGetValue(runId, out PendingRequest? inMemory))
            {
                return inMemory;
            }
        }
        finally
        {
            _gate.Release();
        }

        if (PendingPath(runId) is { } path && File.Exists(path))
        {
            return JsonSerializer.Deserialize<PendingRequest>(await File.ReadAllTextAsync(path, cancellationToken), CheckpointJson);
        }

        return null;
    }

    private async Task ForgetAsync(string runId, StreamingRun run, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _live.Remove(runId);
            _pending.Remove(runId);
        }
        finally
        {
            _gate.Release();
        }

        if (PendingPath(runId) is { } path && File.Exists(path))
        {
            File.Delete(path);
        }

        await run.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (LiveRun live in _live.Values)
        {
            await live.Run.DisposeAsync();
        }

        _live.Clear();
        _store?.Dispose();
        _gate.Dispose();
    }

    private sealed record LiveRun(StreamingRun Run, ExternalRequest Request);

    private sealed record PendingRequest(string RequestId, ApprovalRequest Request);
}
