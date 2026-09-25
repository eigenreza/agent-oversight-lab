using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;

namespace Oversight.Domain.Review;

/// <summary>Decides whether a gated action goes ahead. The experiment uses simulated reviewers; the demo uses a person.</summary>
public interface IReviewer
{
    string Id { get; }

    string Description { get; }

    bool Approves(ProposedAction action, ReportGroundTruth truth);
}
