using Microsoft.Agents.AI.Workflows;
using Oversight.Agents.Runs;
using Oversight.Workflow.Executors;

namespace Oversight.Workflow;

/// <summary>
/// Builds the intake workflow: propose, govern, ask for approval through a request port, finalize.
/// The port is where the workflow halts and a checkpoint is taken; a person can answer minutes or days
/// later, from the same process or after a restart.
/// </summary>
public static class IntakeWorkflow
{
    public const string ProposeId = "propose";

    public const string GovernId = "govern";

    public const string ApprovalPortId = "approval";

    public const string FinalizeId = "finalize";

    public const string StateScope = "intake";

    public const string PlanStateKey = "plan";

    public static Microsoft.Agents.AI.Workflows.Workflow Build(WorkflowServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var propose = new ProposeExecutor(services);
        var govern = new GovernExecutor(services);
        var approval = RequestPort.Create<ApprovalRequest, ApprovalResponse>(ApprovalPortId);
        var finalize = new FinalizeExecutor(services);

        return new WorkflowBuilder(propose)
            .WithName("incident-intake")
            .WithDescription("Reads an incident report, proposes actions, applies the approval policy, asks a person where required, then executes.")
            .AddEdge(propose, govern)
            .AddEdge(govern, approval)
            .AddEdge(approval, finalize)
            .WithOutputFrom(finalize)
            .Build();
    }

    public static IIncidentSystem CreateSystem(string systemId) => systemId switch
    {
        AgentIncidentSystem.SystemId => new AgentIncidentSystem(),
        SingleCallIncidentSystem.SystemId => new SingleCallIncidentSystem(),
        _ => throw new ArgumentOutOfRangeException(nameof(systemId), systemId, "Unknown system id."),
    };
}
