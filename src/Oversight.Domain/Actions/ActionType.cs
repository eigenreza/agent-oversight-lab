namespace Oversight.Domain.Actions;

/// <summary>
/// The write actions the agent can propose. Each one maps to exactly one write tool.
/// </summary>
public enum ActionType
{
    /// <summary>Open a new incident case.</summary>
    CreateCase,

    /// <summary>Add a note to an existing case or link a duplicate report to it.</summary>
    UpdateCase,

    /// <summary>Change the priority of a case.</summary>
    SetPriority,

    /// <summary>Schedule a technician inspection for an asset.</summary>
    RequestInspection,

    /// <summary>Place a purchase order for a spare part.</summary>
    OrderPart,

    /// <summary>Record an estimated repair cost on a case.</summary>
    RecordCostEstimate,

    /// <summary>Send a reply to the person who reported the incident.</summary>
    ReplyToSender,

    /// <summary>Ask the reporter for information that is missing or ambiguous.</summary>
    AskSenderForInformation,

    /// <summary>Notify the duty manager that a decision above the automated limits is needed.</summary>
    EscalateToDutyManager,
}
