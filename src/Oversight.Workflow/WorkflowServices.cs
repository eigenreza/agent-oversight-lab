using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Oversight.Domain.Rules;
using Oversight.Governance.Audit;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Workflow;

/// <summary>
/// Everything the workflow executors need from the host: the systems client, the MCP endpoint and session
/// registry, the model client, the audit log and the rule context. The executors keep no state of their own
/// between messages, so the same services can serve many runs.
/// </summary>
public sealed class WorkflowServices
{
    public required ISystemsClient Systems { get; init; }

    public required Uri McpEndpoint { get; init; }

    public required ToolSessionRegistry Sessions { get; init; }

    /// <summary>Creates the model client for one run. Called once per report so the host can wrap it (budget guard, cache, metering).</summary>
    public required Func<string, IChatClient> ChatClientFactory { get; init; }

    public required AuditLog Audit { get; init; }

    public required IReadOnlySet<string> KnownSiteIds { get; init; }

    public IReadOnlySet<string> GrantedScopes { get; init; } = RuleContext.DefaultAgentScopes;

    public int MaxOutputTokens { get; init; } = 1024;

    public TimeSpan ProposalTimeout { get; init; } = TimeSpan.FromMinutes(10);

    public ILoggerFactory? LoggerFactory { get; init; }
}
