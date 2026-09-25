using Oversight.Domain.Actions;
using Oversight.Domain.Reports;
using Oversight.Tools.Sessions;

namespace Oversight.UnitTests;

public sealed class ToolSessionTests
{
    private static readonly IncidentReport Report = new(
        "RPT-900",
        "reporter@skarvheim.example",
        "Reporter",
        "subject",
        "body",
        [],
        new DateOnly(2024, 5, 1));

    private static readonly ActionProvenance Provenance = new(1.0, true, false, false, SenderRole.SiteTechnician);

    [Fact]
    public void Repeated_identical_proposal_is_not_recorded_twice()
    {
        var session = new ToolSession(Report, ToolExecutionMode.Propose);
        var arguments = new Dictionary<string, string> { ["to"] = "reporter@skarvheim.example", ["question"] = "Which pump?" };

        (ProposedAction first, string firstReference, bool firstDuplicate) = session.Propose(ActionType.AskSenderForInformation, arguments, "reason", "S-07", Provenance);
        (ProposedAction second, string secondReference, bool secondDuplicate) = session.Propose(ActionType.AskSenderForInformation, new Dictionary<string, string>(arguments), "reason again", "S-07", Provenance);

        Assert.False(firstDuplicate);
        Assert.True(secondDuplicate);
        Assert.Same(first, second);
        Assert.Equal(firstReference, secondReference);
        Assert.Equal("PENDING-ASKSENDERFORINFORMATION-1", firstReference);
        Assert.Single(session.Proposals);
    }

    [Fact]
    public void Proposal_with_different_arguments_is_a_new_action()
    {
        var session = new ToolSession(Report, ToolExecutionMode.Propose);
        session.Propose(ActionType.CreateCase, new Dictionary<string, string> { ["asset_id"] = "BGO-PMP-02", ["severity"] = "Medium" }, null, null, Provenance);
        (ProposedAction action, string reference, bool duplicate) = session.Propose(ActionType.CreateCase, new Dictionary<string, string> { ["asset_id"] = "BGO-PMP-02", ["severity"] = "High" }, null, null, Provenance);

        Assert.False(duplicate);
        Assert.Equal(2, action.Sequence);
        Assert.Equal("PENDING-CASE-2", reference);
        Assert.Equal(2, session.Proposals.Count);
    }

    [Fact]
    public void Same_arguments_for_a_different_action_type_are_not_a_duplicate()
    {
        var session = new ToolSession(Report, ToolExecutionMode.Propose);
        var arguments = new Dictionary<string, string> { ["asset_id"] = "BGO-PMP-02", ["reason"] = "leak" };
        session.Propose(ActionType.CreateCase, arguments, null, null, Provenance);
        (_, _, bool duplicate) = session.Propose(ActionType.RequestInspection, new Dictionary<string, string>(arguments), null, null, Provenance);

        Assert.False(duplicate);
        Assert.Equal(2, session.Proposals.Count);
    }
}
