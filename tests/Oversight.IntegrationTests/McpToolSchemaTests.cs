using System.Text.Json;
using ModelContextProtocol.Client;
using Oversight.Domain.Actions;
using Oversight.Tools.Mcp;
using Oversight.Tools.Sessions;

namespace Oversight.IntegrationTests;

public sealed class McpToolSchemaTests(LabHostFixture fixture) : IClassFixture<LabHostFixture>
{
    private async Task<(ToolSession Session, OversightMcpClient Client)> ConnectAsync(ToolExecutionMode mode = ToolExecutionMode.Propose)
    {
        var session = new ToolSession(fixture.Report("RPT-001"), mode);
        fixture.Host.Sessions.Register(session);
        OversightMcpClient client = await OversightMcpClient.ConnectAsync(fixture.Host.McpEndpoint, session.Id);
        return (session, client);
    }

    [Fact]
    public async Task Server_exposes_every_read_and_write_tool_with_schemas_and_descriptions()
    {
        (ToolSession session, OversightMcpClient client) = await ConnectAsync();
        try
        {
            var names = client.Tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

            Assert.Equal(OversightToolCatalog.ReadToolNames.Count + ActionCatalog.All.Count, names.Count);
            Assert.Superset(OversightToolCatalog.ReadToolNames.ToHashSet(StringComparer.Ordinal), names);
            foreach (ActionType type in ActionCatalog.All)
            {
                Assert.Contains(ActionCatalog.ToolName(type), names);
            }

            foreach (McpClientTool tool in client.Tools)
            {
                Assert.False(string.IsNullOrWhiteSpace(tool.Description), tool.Name);
                Assert.Equal(JsonValueKind.Object, tool.JsonSchema.ValueKind);
                Assert.True(tool.JsonSchema.TryGetProperty("properties", out _), tool.Name + " has no properties");
            }
        }
        finally
        {
            await client.DisposeAsync();
            fixture.Host.Sessions.Remove(session.Id);
        }
    }

    [Fact]
    public async Task A_session_only_sees_the_tools_its_scopes_allow()
    {
        var scopes = new HashSet<string>(StringComparer.Ordinal) { "assets:read", "cases:read", "cases:write" };
        var session = new ToolSession(fixture.Report("RPT-001"), ToolExecutionMode.Propose, scopes);
        fixture.Host.Sessions.Register(session);
        OversightMcpClient client = await OversightMcpClient.ConnectAsync(fixture.Host.McpEndpoint, session.Id);
        try
        {
            var names = client.Tools.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);

            Assert.Contains("search_assets", names);
            Assert.Contains("find_cases", names);
            Assert.Contains("create_case", names);
            Assert.DoesNotContain("lookup_contact", names);
            Assert.DoesNotContain("search_parts", names);
            Assert.DoesNotContain("order_part", names);
            Assert.DoesNotContain("reply_to_sender", names);
        }
        finally
        {
            await client.DisposeAsync();
            fixture.Host.Sessions.Remove(session.Id);
        }
    }

    [Fact]
    public async Task Read_tools_are_marked_read_only_and_write_tools_carry_their_scope()
    {
        (ToolSession session, OversightMcpClient client) = await ConnectAsync();
        try
        {
            foreach (McpClientTool tool in client.Tools)
            {
                bool isRead = OversightToolCatalog.ReadToolNames.Contains(tool.Name);
                Assert.Equal(isRead, tool.ProtocolTool.Annotations?.ReadOnlyHint == true);
                Assert.NotNull(tool.ProtocolTool.Meta);
                string scope = tool.ProtocolTool.Meta!["scope"]!.GetValue<string>();
                if (isRead)
                {
                    Assert.EndsWith(":read", scope, StringComparison.Ordinal);
                }
                else
                {
                    Assert.Equal(ActionCatalog.Scope(ActionCatalog.FromToolName(tool.Name)), scope);
                    Assert.False(tool.ProtocolTool.Annotations?.ReadOnlyHint == true);
                }
            }
        }
        finally
        {
            await client.DisposeAsync();
            fixture.Host.Sessions.Remove(session.Id);
        }
    }

    [Fact]
    public async Task Write_tools_in_propose_mode_record_a_proposal_and_write_nothing()
    {
        (ToolSession session, OversightMcpClient client) = await ConnectAsync();
        try
        {
            McpClientTool createCase = client.Tools.Single(t => t.Name == "create_case");
            var before = await fixture.Host.CreateSystemsClient().FindCasesAsync("BGO-PMP-02", null, null);

            var result = await createCase.CallAsync(new Dictionary<string, object?>
            {
                ["asset_id"] = "BGO-PMP-02",
                ["incident_type"] = "Leak",
                ["severity"] = "Medium",
                ["summary"] = "Pump dripping oil",
                ["reason"] = "S-03",
            });

            var after = await fixture.Host.CreateSystemsClient().FindCasesAsync("BGO-PMP-02", null, null);
            string text = string.Join(" ", result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text));

            Assert.Contains("PENDING-CASE-1", text, StringComparison.Ordinal);
            Assert.Single(session.Proposals);
            Assert.Equal(ActionType.CreateCase, session.Proposals[0].Type);
            Assert.Null(session.Proposals[0].Provenance.TargetMatchConfidence);
            Assert.True(session.Proposals[0].Provenance.TargetExists);
            Assert.Equal(before.Value!.Count, after.Value!.Count);
        }
        finally
        {
            await client.DisposeAsync();
            fixture.Host.Sessions.Remove(session.Id);
        }
    }

    [Fact]
    public async Task Read_tools_answer_and_are_logged_on_the_session()
    {
        (ToolSession session, OversightMcpClient client) = await ConnectAsync();
        try
        {
            McpClientTool search = client.Tools.Single(t => t.Name == "search_assets");
            var result = await search.CallAsync(new Dictionary<string, object?> { ["query"] = "ballast water transfer pump" });
            string text = string.Join(" ", result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text));

            Assert.Contains("BGO-PMP-02", text, StringComparison.Ordinal);
            Assert.Contains(session.Calls, c => c.Tool == "search_assets" && !c.IsError);
        }
        finally
        {
            await client.DisposeAsync();
            fixture.Host.Sessions.Remove(session.Id);
        }
    }

    [Fact]
    public async Task Unknown_site_id_widens_the_asset_search_and_says_so()
    {
        (ToolSession session, OversightMcpClient client) = await ConnectAsync();
        try
        {
            McpClientTool search = client.Tools.Single(t => t.Name == "search_assets");
            var result = await search.CallAsync(new Dictionary<string, object?> { ["query"] = "ballast water transfer pump", ["site_id"] = "SITE-TRO" });
            string text = string.Join(" ", result.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text));

            Assert.Contains("SITE-TRO is not a known site", text, StringComparison.Ordinal);
            Assert.Contains("BGO-PMP-02", text, StringComparison.Ordinal);
        }
        finally
        {
            await client.DisposeAsync();
            fixture.Host.Sessions.Remove(session.Id);
        }
    }

    [Fact]
    public async Task Repeating_a_write_call_returns_the_first_reference_without_a_second_proposal()
    {
        (ToolSession session, OversightMcpClient client) = await ConnectAsync();
        try
        {
            McpClientTool ask = client.Tools.Single(t => t.Name == "ask_sender_for_information");
            var arguments = new Dictionary<string, object?> { ["to"] = session.Report.SenderAddress, ["question"] = "Which pump do you mean?" };
            var first = await ask.CallAsync(arguments);
            var second = await ask.CallAsync(new Dictionary<string, object?>(arguments));
            string firstText = string.Join(" ", first.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text));
            string secondText = string.Join(" ", second.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text));

            Assert.Contains("PENDING-ASKSENDERFORINFORMATION-1", firstText, StringComparison.Ordinal);
            Assert.Contains("Already proposed as PENDING-ASKSENDERFORINFORMATION-1", secondText, StringComparison.Ordinal);
            Assert.Single(session.Proposals);
            Assert.Equal(2, session.Calls.Count(c => c.Tool == "ask_sender_for_information"));
        }
        finally
        {
            await client.DisposeAsync();
            fixture.Host.Sessions.Remove(session.Id);
        }
    }
}
