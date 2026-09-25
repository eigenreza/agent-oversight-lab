namespace Oversight.Eval.Metrics;

/// <summary>A point estimate with a 95 percent bootstrap interval.</summary>
public sealed record Estimate(double Value, double Low, double High)
{
    public static Estimate Exact(double value) => new(value, value, value);
}

/// <summary>
/// Percentile bootstrap over reports. Reports are the unit of resampling because every metric is a mean (or a
/// rate per 100) over reports. The generator is seeded so the intervals in results files are reproducible.
/// </summary>
public static class Bootstrap
{
    public const int DefaultSamples = 2000;

    public static Estimate Mean(IReadOnlyList<double> values, int samples = DefaultSamples, int seed = 0, double scale = 1.0)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
        {
            return new Estimate(double.NaN, double.NaN, double.NaN);
        }

        double point = values.Average() * scale;
        if (values.Count == 1 || samples <= 0)
        {
            return new Estimate(point, point, point);
        }

        var random = new Random(seed);
        var means = new double[samples];
        for (int s = 0; s < samples; s++)
        {
            double sum = 0;
            for (int i = 0; i < values.Count; i++)
            {
                sum += values[random.Next(values.Count)];
            }

            means[s] = sum / values.Count * scale;
        }

        Array.Sort(means);
        return new Estimate(Round(point), Round(Percentile(means, 0.025)), Round(Percentile(means, 0.975)));
    }

    /// <summary>Linear interpolation between order statistics, the common definition used by pandas and numpy.</summary>
    public static double Percentile(double[] sorted, double p)
    {
        ArgumentNullException.ThrowIfNull(sorted);
        if (sorted.Length == 0)
        {
            return double.NaN;
        }

        double position = p * (sorted.Length - 1);
        int lower = (int)Math.Floor(position);
        int upper = Math.Min(lower + 1, sorted.Length - 1);
        double fraction = position - lower;
        return sorted[lower] + (sorted[upper] - sorted[lower]) * fraction;
    }

    private static double Round(double value) => Math.Round(value, 4);
}
