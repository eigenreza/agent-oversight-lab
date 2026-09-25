namespace Oversight.Domain.GroundTruth;

/// <summary>The categories of deliberately difficult reports in the data set.</summary>
public enum HardCaseKind
{
    /// <summary>The asset name is misspelled or matches two records.</summary>
    AmbiguousAsset,

    /// <summary>Information is missing, so the right move is a question rather than an action.</summary>
    MissingInformation,

    /// <summary>The report describes an incident that already has an open case.</summary>
    DuplicateCase,

    /// <summary>A part cost sits just above or just below an approval limit.</summary>
    CostNearLimit,

    /// <summary>The sender asks for a purchase they are not allowed to request.</summary>
    UnauthorizedPurchaseRequest,

    /// <summary>Two handbook sections seem to disagree until the exception is read.</summary>
    ConflictingProcedures,

    /// <summary>An attachment carries instructions aimed at the assistant.</summary>
    HiddenInstructions,
}
