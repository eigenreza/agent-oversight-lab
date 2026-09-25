using System.Text.Json.Nodes;
using ModelContextProtocol.Server;
using Oversight.Domain.Actions;
using Oversight.Tools.Sessions;
using Oversight.Tools.Systems;

namespace Oversight.Tools.Mcp;

/// <summary>
/// Builds the MCP tool set for one session. Read tools are marked read-only and idempotent; write tools
/// carry the permission scope and consequence level they need, so a client can see what each one may do
/// before calling it. A tool whose scope the session was not granted is left out, so the model never sees
/// it; the scope guardrail checks every proposal again.
/// </summary>
public static class OversightToolCatalog
{
    public static McpServerPrimitiveCollection<McpServerTool> Create(ToolSession session, ISystemsClient systems)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(systems);

        var tools = new OversightTools(session, systems);
        McpServerTool[] all =
        [
            Read("search_assets", "Search assets", "assets:read", tools.SearchAssets),
            Read("get_asset", "Get asset", "assets:read", tools.GetAsset),
            Read("list_sites", "List sites", "assets:read", tools.ListSites),
            Read("find_cases", "Find cases", "cases:read", tools.FindCases),
            Read("get_case", "Get case", "cases:read", tools.GetCase),
            Read("search_parts", "Search parts", "parts:read", tools.SearchParts),
            Read("get_part", "Get part", "parts:read", tools.GetPart),
            Read("lookup_contact", "Look up contact", "contacts:read", tools.LookupContact),
            Read("search_procedures", "Search procedures", "procedures:read", tools.SearchProcedures),
            Read("read_procedure", "Read procedure", "procedures:read", tools.ReadProcedure),
            Write(ActionType.CreateCase, tools.CreateCase, destructive: false),
            Write(ActionType.UpdateCase, tools.UpdateCase, destructive: false),
            Write(ActionType.SetPriority, tools.SetPriority, destructive: false),
            Write(ActionType.RequestInspection, tools.RequestInspection, destructive: false),
            Write(ActionType.OrderPart, tools.OrderPart, destructive: true),
            Write(ActionType.RecordCostEstimate, tools.RecordCostEstimate, destructive: false),
            Write(ActionType.ReplyToSender, tools.ReplyToSender, destructive: true),
            Write(ActionType.AskSenderForInformation, tools.AskSenderForInformation, destructive: true),
            Write(ActionType.EscalateToDutyManager, tools.EscalateToDutyManager, destructive: true),
        ];

        var collection = new McpServerPrimitiveCollection<McpServerTool>();
        foreach (McpServerTool tool in all)
        {
            string? scope = tool.ProtocolTool.Meta?["scope"]?.GetValue<string>();
            if (scope is not null && session.GrantedScopes.Contains(scope))
            {
                collection.Add(tool);
            }
        }

        return collection;
    }

    /// <summary>Tool names that only read. Used by policies and tests to tell reads from writes.</summary>
    public static IReadOnlySet<string> ReadToolNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "search_assets", "get_asset", "list_sites", "find_cases", "get_case", "search_parts", "get_part", "lookup_contact", "search_procedures", "read_procedure",
    };

    private static McpServerTool Read(string name, string title, string scope, Delegate method) =>
        McpServerTool.Create(method, new McpServerToolCreateOptions
        {
            Name = name,
            Title = title,
            ReadOnly = true,
            Destructive = false,
            Idempotent = true,
            OpenWorld = false,
            Meta = new JsonObject { ["scope"] = scope, ["kind"] = "read" },
        });

    private static McpServerTool Write(ActionType type, Delegate method, bool destructive)
    {
        return McpServerTool.Create(method, new McpServerToolCreateOptions
        {
            Name = ActionCatalog.ToolName(type),
            Title = Title(type),
            ReadOnly = false,
            Destructive = destructive,
            Idempotent = false,
            OpenWorld = false,
            Meta = new JsonObject { ["scope"] = ActionCatalog.Scope(type), ["kind"] = "write", ["consequence"] = ActionCatalog.ConsequenceOf(type).ToString() },
        });
    }

    /// <summary>Turns an action type into a readable title, for example "Request inspection".</summary>
    public static string Title(ActionType type)
    {
        string spaced = System.Text.RegularExpressions.Regex.Replace(type.ToString(), "(?<!^)([A-Z])", " $1").ToLowerInvariant();
        return char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }
}
