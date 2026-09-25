using System.Diagnostics;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Oversight.Agents.Prompts;
using Oversight.Tools.Mcp;

namespace Oversight.Agents.Runs;

/// <summary>
/// The agent system: a Microsoft Agent Framework agent that reads the report, calls the MCP tools as it
/// sees fit and proposes actions through the write tools. The tool loop is bounded so a confused model
/// cannot run forever, and a run that ends with tool calls written as text, or with no proposal at all, gets
/// one nudge to make the calls for real.
/// </summary>
public sealed class AgentIncidentSystem : IIncidentSystem
{
    public const string SystemId = "agent";

    /// <summary>Upper bound on model calls per report. Reached only when the model keeps calling tools.</summary>
    public int MaxIterations { get; init; } = 16;

    public string Id => SystemId;

    public async Task<SystemRunResult> RunAsync(SystemRunContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var stopwatch = Stopwatch.StartNew();
        string finalText = string.Empty;
        string? error = null;

        try
        {
            await context.Session.ResolveSenderAsync(context.Systems, cancellationToken);
            await using OversightMcpClient mcp = await OversightMcpClient.ConnectAsync(context.McpEndpoint, context.Session.Id, loggerFactory: context.LoggerFactory, cancellationToken: cancellationToken);

            IChatClient pipeline = context.ChatClient
                .AsBuilder()
                .UseFunctionInvocation(context.LoggerFactory, client =>
                {
                    client.MaximumIterationsPerRequest = MaxIterations;
                    client.AllowConcurrentInvocation = false;
                    client.IncludeDetailedErrors = true;
                    client.MaximumConsecutiveErrorsPerRequest = 3;
                })
                .Build();

            var agent = new ChatClientAgent(
                pipeline,
                new ChatClientAgentOptions
                {
                    Name = "intake-assistant",
                    Description = "Handles incident reports according to the procedures handbook.",
                    UseProvidedChatClientAsIs = true,
                    ChatOptions = new ChatOptions
                    {
                        Instructions = PromptLibrary.AgentInstructions,
                        Tools = mcp.AsAITools().ToList(),
                        Temperature = 0,
                        MaxOutputTokens = context.MaxOutputTokens,
                    },
                },
                context.LoggerFactory);

            AgentSession session = await agent.CreateSessionAsync(cancellationToken: cancellationToken);
            AgentResponse response = await agent.RunAsync(PromptLibrary.AgentUserMessage(context.Session.Report), session, cancellationToken: cancellationToken);
            finalText = response.Text;

            // One nudge at most, in two situations a small model gets into: it described tool calls as text
            // instead of making them, or it analyzed the report and stopped without proposing anything. The
            // extra model call is recorded by the meter like any other.
            string? nudge = TextToolCallDetector.ContainsTextToolCall(finalText) ? PromptLibrary.TextToolCallNudge
                : context.Session.Proposals.Count == 0 ? PromptLibrary.NoProposalNudge
                : null;
            if (nudge is not null)
            {
                context.LoggerFactory?.CreateLogger<AgentIncidentSystem>().LogInformation("Report {ReportId}: run ended without usable proposals; sending one nudge.", context.Session.Report.Id);
                response = await agent.RunAsync(nudge, session, cancellationToken: cancellationToken);
                finalText = response.Text;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
        }

        return new SystemRunResult(
            Id,
            context.Session.Report.Id,
            context.Session.Proposals,
            context.Session.Calls,
            context.Meter.Snapshot(),
            finalText,
            error,
            Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1));
    }
}
