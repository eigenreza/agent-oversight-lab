namespace Oversight.Domain.Rules;

/// <summary>A guardrail that an action breaks. Any violation blocks the action under every policy that applies rules.</summary>
public sealed record RuleViolation(string RuleId, string Message);
