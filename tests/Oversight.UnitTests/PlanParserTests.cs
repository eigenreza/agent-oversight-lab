using Oversight.Agents.Runs;
using Oversight.Domain.Actions;

namespace Oversight.UnitTests;

public sealed class PlanParserTests
{
    [Fact]
    public void Parses_a_plain_json_plan()
    {
        ParsedPlan plan = PlanParser.Parse("""{"actions":[{"type":"create_case","arguments":{"asset_id":"BGO-PMP-02","incident_type":"Leak","severity":"Medium","summary":"x"},"reason":"leak","cited_procedure":"S-03"}],"summary":"done"}""");

        Assert.True(plan.IsValid);
        PlannedAction action = Assert.Single(plan.Actions);
        Assert.Equal(ActionType.CreateCase, action.Type);
        Assert.Equal("BGO-PMP-02", action.Arguments["asset_id"]);
        Assert.Equal("S-03", action.CitedProcedure);
        Assert.Equal("done", plan.Summary);
    }

    [Fact]
    public void Strips_markdown_fences_and_leading_prose()
    {
        ParsedPlan plan = PlanParser.Parse("Here is the plan:\n```json\n{\"actions\": [], \"summary\": \"nothing to do\"}\n```\n");

        Assert.True(plan.IsValid);
        Assert.Empty(plan.Actions);
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("""{"summary":"missing actions"}""")]
    [InlineData("""{"actions":[{"type":"delete_everything","arguments":{}}]}""")]
    [InlineData("""{"actions":[{"type":"create_case","arguments":"asset"}]}""")]
    public void Rejects_malformed_plans_with_a_reason(string text)
    {
        ParsedPlan plan = PlanParser.Parse(text);

        Assert.False(plan.IsValid);
        Assert.False(string.IsNullOrWhiteSpace(plan.Error));
    }

    [Fact]
    public void Numeric_and_null_arguments_become_strings_or_are_dropped()
    {
        ParsedPlan plan = PlanParser.Parse("""{"actions":[{"type":"order_part","arguments":{"part_id":"PRT-1005","quantity":2,"case_id":"NEW-CASE","deliver_to_site_id":null}}]}""");

        Assert.True(plan.IsValid);
        Assert.Equal("2", plan.Actions[0].Arguments["quantity"]);
        Assert.False(plan.Actions[0].Arguments.ContainsKey("deliver_to_site_id"));
    }
}
