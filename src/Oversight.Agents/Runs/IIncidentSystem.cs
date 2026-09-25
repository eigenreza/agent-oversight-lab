using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Oversight.Agents.Metering;
using Oversight.Domain.Actions;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Agents.Runs;

/// <summary>What a system needs to handle one report: the session, the systems, the tool server address and a metered model.</summary>
public sealed record SystemRunContext(
    ToolSession Session,
    ISystemsClient Systems,
    Uri McpEndpoint,
    IChatClient ChatClient,
    RunMeter Meter,
    int MaxOutputTokens,
    ILoggerFactory? LoggerFactory);

/// <summary>What a system produced for one report. Policies are applied later, offline, to the proposals.</summary>
public sealed record SystemRunResult(
    string SystemId,
    string ReportId,
    IReadOnlyList<ProposedAction> Proposals,
    IReadOnlyList<ToolCallRecord> ToolCalls,
    RunUsage Usage,
    string FinalText,
    string? Error,
    double WallTimeMs);

/// <summary>A way of turning a report into proposed actions. Two implementations are compared: single_call and agent.</summary>
public interface IIncidentSystem
{
    string Id { get; }

    Task<SystemRunResult> RunAsync(SystemRunContext context, CancellationToken cancellationToken = default);
}
