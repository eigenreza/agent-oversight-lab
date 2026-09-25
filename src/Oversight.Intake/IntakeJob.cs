using Oversight.Domain.Reports;

namespace Oversight.Intake;

/// <summary>One report waiting to be processed, with the system and policy it should run under.</summary>
public sealed record IntakeJob(string JobId, IncidentReport Report, string SystemId, string PolicyId, int Attempt)
{
    /// <summary>The idempotency key: the same report under the same system and policy is processed once.</summary>
    public static string KeyFor(string reportId, string systemId, string policyId) => $"{reportId}:{systemId}:{policyId}";
}

public enum IntakeJobStatus
{
    Queued,
    Running,
    Retrying,
    PendingApproval,
    Completed,
    DeadLettered,
}

/// <summary>What the service knows about a job, for the demo page and for tests.</summary>
public sealed record IntakeJobState(string JobId, string ReportId, string SystemId, string PolicyId, IntakeJobStatus Status, int Attempts, string? LastError, string? RunId);

/// <summary>A job that failed more times than allowed. Nothing retries it automatically; a person decides.</summary>
public sealed record DeadLetter(IntakeJob Job, int Attempts, string Reason);

public sealed class IntakeOptions
{
    public const string SectionName = "Intake";

    /// <summary>How many times a job is tried before it is dead-lettered.</summary>
    public int MaxAttempts { get; set; } = 3;

    /// <summary>First retry delay. Later retries double it and add jitter.</summary>
    public TimeSpan BaseDelay { get; set; } = TimeSpan.FromSeconds(2);

    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Queue capacity. Enqueue waits when the queue is full instead of dropping reports.</summary>
    public int Capacity { get; set; } = 256;
}
