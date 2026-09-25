using System.Text.Json;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Oversight.Agents.Metering;
using Oversight.Agents.Runs;
using Oversight.Domain.Actions;
using Oversight.Domain.Reports;
using Oversight.Governance.Audit;
using Oversight.Tools.Sessions;

namespace Oversight.Workflow.Executors;

/// <summary>
/// Stage one: run the chosen system over the report in propose mode. The model's write tools only record
/// proposals here; the session is removed from the registry before the batch leaves this executor, so no later
/// tool call can reach it.
/// </summary>
public sealed class ProposeExecutor(WorkflowServices services) : Executor<IntakeRequest>(IntakeWorkflow.ProposeId)
{
    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) =>
        base.ConfigureProtocol(protocolBuilder).SendsMessage<ProposalBatch>();

    public override async ValueTask HandleAsync(IntakeRequest message, IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(context);
        IncidentReport report = message.Report;

        services.Audit.Append(
            AuditEventKind.ReportReceived,
            report.Id,
            null,
            "intake",
            $"report from {report.SenderAddress} handled by {message.SystemId} under policy {message.PolicyId}: {report.Subject}");

        var session = new ToolSession(report, ToolExecutionMode.Propose, services.GrantedScopes);
        services.Sessions.Register(session);
        SystemRunResult result;
        try
        {
            var meter = new RunMeter();
            IChatClient chatClient = services.ChatClientFactory(report.Id).AsBuilder().Use(inner => new MeteringChatClient(inner, meter)).Build();
            IIncidentSystem system = IntakeWorkflow.CreateSystem(message.SystemId);
            var runContext = new SystemRunContext(session, services.Systems, services.McpEndpoint, chatClient, meter, services.MaxOutputTokens, services.LoggerFactory);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(services.ProposalTimeout);
            try
            {
                result = await system.RunAsync(runContext, timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                result = new SystemRunResult(message.SystemId, report.Id, session.Proposals, session.Calls, meter.Snapshot(), string.Empty, "timed out while proposing", services.ProposalTimeout.TotalMilliseconds);
            }
        }
        finally
        {
            services.Sessions.Remove(session.Id);
        }

        foreach (ProposedAction action in result.Proposals)
        {
            services.Audit.Append(
                AuditEventKind.ActionProposed,
                report.Id,
                action.Id,
                message.SystemId,
                $"proposed {ActionCatalog.ToolName(action.Type)}" + (action.Reason is null ? string.Empty : ": " + action.Reason),
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["arguments"] = JsonSerializer.Serialize(action.Arguments),
                    ["cited_procedure"] = action.CitedProcedure ?? string.Empty,
                });
        }

        await context.SendMessageAsync(
            new ProposalBatch(report, message.SystemId, message.PolicyId, result.Proposals, session.ProcedureDisagreement, result.Usage, result.WallTimeMs, result.Error),
            cancellationToken);
    }
}
