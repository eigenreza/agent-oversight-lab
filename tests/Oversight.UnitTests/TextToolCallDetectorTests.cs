using Oversight.Agents.Runs;

namespace Oversight.UnitTests;

public sealed class TextToolCallDetectorTests
{
    [Theory]
    [InlineData("I will add a note.\n```json\n{\n  \"name\": \"update_case\",\n  \"arguments\": {\n    \"case_id\": \"CASE-24031\"\n  }\n}\n```")]
    [InlineData("{\"type\": \"request_inspection\", \"arguments\": {\"asset_id\": \"BGO-PMP-01\"}}")]
    public void Recognizes_tool_calls_written_as_text(string text) =>
        Assert.True(TextToolCallDetector.ContainsTextToolCall(text));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("I opened a case for the ballast pump (PENDING-CASE-1), requested no inspection because the severity is medium, and replied to the reporter.")]
    [InlineData("The arguments for the severity decision come from section S-03.")]
    [InlineData("{\"name\": \"Lars Eikeland\"} is the contact record")]
    public void Ignores_ordinary_summaries(string? text) =>
        Assert.False(TextToolCallDetector.ContainsTextToolCall(text));
}
