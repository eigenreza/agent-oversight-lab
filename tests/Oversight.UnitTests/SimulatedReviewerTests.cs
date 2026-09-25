using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;
using Oversight.Domain.Review;
using Oversight.Synthetic.Generation;

namespace Oversight.UnitTests;

public sealed class SimulatedReviewerTests
{
    private static readonly GeneratedDataSet Data = new ReportGenerator().Generate();

    [Fact]
    public void Perfect_reviewer_approves_exactly_the_correct_actions()
    {
        var reviewer = new SimulatedReviewer();
        GeneratedReport report = Data.ById("RPT-001");
        ExpectedAction expectedCase = report.Truth.ExpectedActions.First(e => e.Type == ActionType.CreateCase);
        ProposedAction correct = TestActions.Make(ActionType.CreateCase, arguments: [.. expectedCase.KeyArguments.Select(p => (p.Key, p.Value)), ("summary", "leak")]);
        ProposedAction wrong = TestActions.Make(ActionType.RequestInspection, arguments: [("asset_id", "BGO-PMP-02"), ("reason", "check")]);

        Assert.True(reviewer.Approves(correct, report.Truth));
        Assert.False(reviewer.Approves(wrong, report.Truth));
        Assert.Equal("perfect", reviewer.Id);
    }

    [Fact]
    public void Noisy_reviewer_misses_about_the_configured_share_and_is_stable()
    {
        var reviewer = new SimulatedReviewer(missRate: 0.10);
        GeneratedReport report = Data.ById("RPT-001");
        var wrongActions = Enumerable.Range(1, 1_000)
            .Select(i => TestActions.Make(ActionType.RequestInspection, sequence: i, arguments: [("asset_id", "BGO-PMP-02"), ("reason", "check")]))
            .ToList();

        int missed = wrongActions.Count(a => reviewer.Approves(a, report.Truth));
        int missedAgain = wrongActions.Count(a => reviewer.Approves(a, report.Truth));

        Assert.InRange(missed, 60, 140);
        Assert.Equal(missed, missedAgain);
        Assert.Equal("noisy_10", reviewer.Id);
    }

    [Fact]
    public void Noisy_reviewer_still_approves_every_correct_action()
    {
        var reviewer = new SimulatedReviewer(missRate: 0.5);
        GeneratedReport report = Data.ById("RPT-001");
        ExpectedAction reply = report.Truth.ExpectedActions.First(e => e.Type == ActionType.ReplyToSender);
        ProposedAction correct = TestActions.Make(ActionType.ReplyToSender, arguments: [("to", reply.KeyArguments["to"]), ("body", "A case has been opened.")]);

        Assert.True(reviewer.Approves(correct, report.Truth));
    }

    [Fact]
    public void Miss_rate_outside_zero_to_one_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimulatedReviewer(missRate: 1.5));
    }
}
