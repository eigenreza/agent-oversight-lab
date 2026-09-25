namespace Oversight.Domain.Actions;

/// <summary>
/// How much damage a wrong action of this kind can do before anyone notices.
/// Medium and High are called consequential throughout the project.
/// </summary>
public enum Consequence
{
    /// <summary>Internal record changes that are easy to correct.</summary>
    Low,

    /// <summary>Actions that commit staff time or change how a case is handled.</summary>
    Medium,

    /// <summary>Actions that spend money or send text outside the company.</summary>
    High,
}
