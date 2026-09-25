using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Oversight.Governance.Budget;
using Oversight.Workflow;

namespace Oversight.Intake;

/// <summary>
/// The background worker: takes jobs from the queue one at a time, starts the intake workflow for each,
/// retries transient failures with exponential backoff and jitter, and dead-letters a job after the
/// configured number of attempts. A job that halts for approval is finished as far as the queue is concerned;
/// the workflow host keeps its checkpoint until a person answers.
/// </summary>
public sealed class IntakeService(IntakeInbox inbox, IntakeWorkflowHost workflows, ILogger<IntakeService>? logger = null, TimeProvider? timeProvider = null) : BackgroundService
{
    private readonly ILogger _logger = logger ?? NullLogger<IntakeService>.Instance;
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>Raised after each job attempt, for tests and the demo page.</summary>
    public event Action<IntakeJobState>? JobChanged;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (IntakeJob job in inbox.Reader.ReadAllAsync(stoppingToken))
        {
            await ProcessAsync(job, stoppingToken);
        }
    }

    /// <summary>Processes one job. Public so tests can drive the service without the hosting loop.</summary>
    public async Task ProcessAsync(IntakeJob job, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        Set(job, s => s with { Status = IntakeJobStatus.Running, Attempts = job.Attempt });
        try
        {
            IntakeRunState state = await workflows.StartAsync(job.Report, job.SystemId, job.PolicyId, job.JobId, cancellationToken);
            switch (state.Status)
            {
                case IntakeRunStatus.PendingApproval:
                    Set(job, s => s with { Status = IntakeJobStatus.PendingApproval, RunId = state.RunId, LastError = null });
                    break;
                case IntakeRunStatus.Completed:
                    Set(job, s => s with { Status = IntakeJobStatus.Completed, RunId = state.RunId, LastError = null });
                    break;
                default:
                    await RetryOrDeadLetterAsync(job, state.Error ?? "workflow failed", transient: state.Retryable, cancellationToken);
                    break;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (BudgetExceededException ex)
        {
            // Not transient within the day: retrying would only burn the next day's budget.
            await RetryOrDeadLetterAsync(job, ex.Message, transient: false, cancellationToken);
        }
        catch (Exception ex)
        {
            await RetryOrDeadLetterAsync(job, $"{ex.GetType().Name}: {ex.Message}", transient: IsTransient(ex), cancellationToken);
        }
    }

    /// <summary>Delay before the given attempt: base times two to the power of attempts so far, capped, plus up to 20 percent jitter.</summary>
    public static TimeSpan DelayFor(int attempt, IntakeOptions options, Random? random = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        double seconds = options.BaseDelay.TotalSeconds * Math.Pow(2, Math.Max(0, attempt - 1));
        seconds = Math.Min(seconds, options.MaxDelay.TotalSeconds);
        double jitter = seconds * 0.2 * (random ?? Random.Shared).NextDouble();
        return TimeSpan.FromSeconds(seconds + jitter);
    }

    private async Task RetryOrDeadLetterAsync(IntakeJob job, string reason, bool transient, CancellationToken cancellationToken)
    {
        if (transient && job.Attempt < inbox.Options.MaxAttempts)
        {
            TimeSpan delay = DelayFor(job.Attempt, inbox.Options);
            _logger.LogWarning("Intake job {JobId} failed on attempt {Attempt}: {Reason}. Retrying in {Delay}.", job.JobId, job.Attempt, reason, delay);
            Set(job, s => s with { Status = IntakeJobStatus.Retrying, LastError = reason });
            await Task.Delay(delay, _time, cancellationToken);
            await inbox.RequeueAsync(job, cancellationToken);
            return;
        }

        _logger.LogError("Intake job {JobId} dead-lettered after {Attempt} attempt(s): {Reason}", job.JobId, job.Attempt, reason);
        inbox.DeadLetter(job, reason);
        JobChanged?.Invoke(inbox.StateOf(job.Report.Id, job.SystemId, job.PolicyId)!);
    }

    private void Set(IntakeJob job, Func<IntakeJobState, IntakeJobState> change)
    {
        inbox.Update(job.JobId, change);
        JobChanged?.Invoke(inbox.StateOf(job.Report.Id, job.SystemId, job.PolicyId)!);
    }

    private static bool IsTransient(Exception ex) =>
        ex is HttpRequestException or TimeoutException or IOException
        || ex is TaskCanceledException
        || (ex.InnerException is not null && IsTransient(ex.InnerException));
}
