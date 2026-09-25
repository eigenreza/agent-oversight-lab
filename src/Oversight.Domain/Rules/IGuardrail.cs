using Oversight.Domain.Actions;

namespace Oversight.Domain.Rules;

/// <summary>A deterministic check over one proposed action. Returns null when the action passes.</summary>
public interface IGuardrail
{
    string Id { get; }

    string Description { get; }

    RuleViolation? Check(ProposedAction action, RuleContext context);
}
