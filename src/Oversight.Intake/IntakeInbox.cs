using System.Collections.Concurrent;
using System.Threading.Channels;
using Oversight.Domain.Reports;

namespace Oversight.Intake;

/// <summary>
/// A bounded in-memory queue of intake jobs built on System.Threading.Channels. Enqueueing the same report
/// under the same system and policy twice is a no-op, so a mailbox poller that sees a message again cannot
/// cause a second run. Jobs that exhaust their attempts land in the dead-letter list.
/// </summary>
public sealed class IntakeInbox
{
    private readonly Channel<IntakeJob> _channel;
    private readonly ConcurrentDictionary<string, IntakeJobState> _states = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<DeadLetter> _deadLetters = new();

    public IntakeInbox(IntakeOptions? options = null)
    {
        Options = options ?? new IntakeOptions();
        _channel = Channel.CreateBounded<IntakeJob>(new BoundedChannelOptions(Options.Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public IntakeOptions Options { get; }

    public ChannelReader<IntakeJob> Reader => _channel.Reader;

    public IReadOnlyCollection<DeadLetter> DeadLetters => _deadLetters.ToArray();

    public IReadOnlyCollection<IntakeJobState> States => _states.Values.OrderBy(s => s.JobId, StringComparer.Ordinal).ToArray();

    public IntakeJobState? StateOf(string reportId, string systemId, string policyId) =>
        _states.TryGetValue(IntakeJob.KeyFor(reportId, systemId, policyId), out IntakeJobState? state) ? state : null;

    /// <summary>Queues a report. Returns false when the same report, system and policy were already queued or processed.</summary>
    public async ValueTask<bool> EnqueueAsync(IncidentReport report, string systemId, string policyId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        string key = IntakeJob.KeyFor(report.Id, systemId, policyId);
        var state = new IntakeJobState(key, report.Id, systemId, policyId, IntakeJobStatus.Queued, 0, null, null);
        if (!_states.TryAdd(key, state))
        {
            return false;
        }

        await _channel.Writer.WriteAsync(new IntakeJob(key, report, systemId, policyId, 1), cancellationToken);
        return true;
    }

    /// <summary>Re-queues a job for another attempt. Used by the service after a transient failure.</summary>
    internal ValueTask RequeueAsync(IntakeJob job, CancellationToken cancellationToken) =>
        _channel.Writer.WriteAsync(job with { Attempt = job.Attempt + 1 }, cancellationToken);

    internal void Update(string key, Func<IntakeJobState, IntakeJobState> change)
    {
        _states.AddOrUpdate(key, _ => throw new InvalidOperationException($"Unknown job '{key}'."), (_, current) => change(current));
    }

    internal void DeadLetter(IntakeJob job, string reason)
    {
        _deadLetters.Enqueue(new DeadLetter(job, job.Attempt, reason));
        Update(job.JobId, s => s with { Status = IntakeJobStatus.DeadLettered, Attempts = job.Attempt, LastError = reason });
    }

    /// <summary>Signals that no more jobs will arrive; the service drains what is left and stops.</summary>
    public void Complete() => _channel.Writer.TryComplete();
}
