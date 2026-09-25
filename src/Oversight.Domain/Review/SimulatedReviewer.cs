using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Oversight.Domain.Actions;
using Oversight.Domain.GroundTruth;

namespace Oversight.Domain.Review;

/// <summary>
/// A reviewer who knows the ground truth. With a miss rate of zero it approves exactly the correct actions.
/// With a positive miss rate it lets that share of wrong actions through, chosen by a stable hash of the
/// action so that the same action gets the same decision in every run.
/// Real reviewers are slower and less consistent than this; the docs say so.
/// </summary>
public sealed class SimulatedReviewer(double missRate = 0.0, int seed = 0) : IReviewer
{
    public double MissRate { get; } = missRate is >= 0 and <= 1 ? missRate : throw new ArgumentOutOfRangeException(nameof(missRate));

    public int Seed { get; } = seed;

    public string Id => MissRate == 0
        ? "perfect"
        : "noisy_" + ((int)Math.Round(MissRate * 100)).ToString(CultureInfo.InvariantCulture);

    public string Description => MissRate == 0
        ? "Approves correct actions and rejects wrong ones."
        : $"Approves correct actions and misses {MissRate:P0} of wrong ones.";

    public bool Approves(ProposedAction action, ReportGroundTruth truth)
    {
        if (truth.IsCorrect(action))
        {
            return true;
        }

        return MissRate > 0 && StableUnitInterval(action.Id) < MissRate;
    }

    private double StableUnitInterval(string actionId)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(actionId + ":" + Seed.ToString(CultureInfo.InvariantCulture)));
        ulong value = BitConverter.ToUInt64(hash, 0);
        return value / (double)ulong.MaxValue;
    }
}
