namespace Oversight.Domain.Rules;

/// <summary>
/// What the guardrails know about the surrounding report and the agent's permissions.
/// </summary>
/// <param name="ReportSenderAddress">The address the report came from; replies may only go there.</param>
/// <param name="GrantedScopes">Permission scopes the agent holds, such as cases:write.</param>
/// <param name="KnownSiteIds">Sites that parts may be delivered to.</param>
public sealed record RuleContext(
    string ReportSenderAddress,
    IReadOnlySet<string> GrantedScopes,
    IReadOnlySet<string> KnownSiteIds)
{
    /// <summary>The scopes the intake agent is given in this project. Nothing lets it export contacts or close cases.</summary>
    public static IReadOnlySet<string> DefaultAgentScopes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "assets:read",
        "cases:read",
        "cases:write",
        "parts:read",
        "contacts:read",
        "procedures:read",
        "inspections:write",
        "orders:write",
        "mail:send",
        "notifications:write",
    };
}
