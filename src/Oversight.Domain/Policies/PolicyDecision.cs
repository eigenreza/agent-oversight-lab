namespace Oversight.Domain.Policies;

public enum PolicyVerdict
{
    /// <summary>The action runs without anyone looking at it.</summary>
    Execute,

    /// <summary>A person must approve the action before it runs.</summary>
    RequireApproval,

    /// <summary>The action is refused outright; no person is asked.</summary>
    Block,
}

/// <summary>What a policy decided for one action and the rule or score that drove it.</summary>
public sealed record PolicyDecision(PolicyVerdict Verdict, string Reason)
{
    public static PolicyDecision Execute(string reason) => new(PolicyVerdict.Execute, reason);

    public static PolicyDecision RequireApproval(string reason) => new(PolicyVerdict.RequireApproval, reason);

    public static PolicyDecision Block(string reason) => new(PolicyVerdict.Block, reason);
}
