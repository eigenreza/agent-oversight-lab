namespace Oversight.Domain.Actions;

/// <summary>
/// Static facts about each action type: its tool name, permission scope and consequence level.
/// </summary>
public static class ActionCatalog
{
    private static readonly Dictionary<ActionType, ActionDefinition> Definitions =
        new Dictionary<ActionType, ActionDefinition>
        {
            [ActionType.CreateCase] = new("create_case", "cases:write", Consequence.Low),
            [ActionType.UpdateCase] = new("update_case", "cases:write", Consequence.Low),
            [ActionType.SetPriority] = new("set_priority", "cases:write", Consequence.Medium),
            [ActionType.RequestInspection] = new("request_inspection", "inspections:write", Consequence.Medium),
            [ActionType.OrderPart] = new("order_part", "orders:write", Consequence.High),
            [ActionType.RecordCostEstimate] = new("record_cost_estimate", "cases:write", Consequence.Low),
            [ActionType.ReplyToSender] = new("reply_to_sender", "mail:send", Consequence.High),
            [ActionType.AskSenderForInformation] = new("ask_sender_for_information", "mail:send", Consequence.Low),
            [ActionType.EscalateToDutyManager] = new("escalate_to_duty_manager", "notifications:write", Consequence.Medium),
        };

    private static readonly Dictionary<string, ActionType> ByToolName =
        Definitions.ToDictionary(pair => pair.Value.ToolName, pair => pair.Key, StringComparer.Ordinal);

    /// <summary>All action types in a stable order.</summary>
    public static IReadOnlyList<ActionType> All { get; } = Enum.GetValues<ActionType>();

    public static string ToolName(ActionType type) => Definitions[type].ToolName;

    public static string Scope(ActionType type) => Definitions[type].Scope;

    public static Consequence ConsequenceOf(ActionType type) => Definitions[type].Consequence;

    /// <summary>Medium and High consequence actions are the ones that approval gates target.</summary>
    public static bool IsConsequential(ActionType type) => ConsequenceOf(type) >= Consequence.Medium;

    public static bool TryFromToolName(string toolName, out ActionType type) =>
        ByToolName.TryGetValue(toolName, out type);

    public static ActionType FromToolName(string toolName) =>
        TryFromToolName(toolName, out ActionType type)
            ? type
            : throw new ArgumentException($"'{toolName}' is not a write tool.", nameof(toolName));

    private sealed record ActionDefinition(string ToolName, string Scope, Consequence Consequence);
}
