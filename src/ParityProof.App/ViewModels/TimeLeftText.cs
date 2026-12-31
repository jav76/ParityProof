using System;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Turns estimates of the remaining time into words that do not jump.
/// </summary>
/// <remarks>
/// The first words appear once the estimate has stayed within a quarter of the same value for five seconds. Other words
/// replace them once the estimate has disagreed with them for five seconds. The time of a pause does not count.
/// </remarks>
internal sealed class TimeLeftText
{
    private const double TOLERANCE = 0.25;
    private const int MINUTES_PER_HOUR = 60;

    private static readonly TimeSpan _holdTime = TimeSpan.FromSeconds(5);

    private TimeSpan _firstEstimate;
    private TimeSpan _heldSince;

    /// <summary>
    /// For example "About 2 minutes left". Null while the time is not known well enough.
    /// </summary>
    public string? Text { get; private set; }

    /// <param name="estimate">Zero while it is unknown.</param>
    /// <param name="elapsed">How long the operation has been running, without its pauses.</param>
    public void Update(TimeSpan estimate, TimeSpan elapsed)
    {
        if (estimate <= TimeSpan.Zero)
        {
            return;
        }

        string words = Describe(estimate);
        if (Text is null && (estimate - _firstEstimate).Duration() > _firstEstimate * TOLERANCE)
        {
            _firstEstimate = estimate;
            _heldSince = elapsed;
        }
        else if (words == Text)
        {
            _heldSince = elapsed;
        }

        if (elapsed - _heldSince >= _holdTime)
        {
            Text = words;
            _heldSince = elapsed;
        }
    }

    private static string Describe(TimeSpan estimate)
    {
        if (estimate < TimeSpan.FromMinutes(1))
        {
            return "Less than a minute left";
        }

        int minutes = estimate.TotalMinutes switch
        {
            < 9.5 => RoundTo(1),
            < 57.5 => RoundTo(5),
            _ => RoundTo(10)
        };
        (int hours, int rest) = Math.DivRem(minutes, MINUTES_PER_HOUR);
        string words = (hours, rest) switch
        {
            (0, _) => Count(rest, "minute"),
            (_, 0) => Count(hours, "hour"),
            _ => $"{Count(hours, "hour")} {Count(rest, "minute")}"
        };
        return $"About {words} left";

        int RoundTo(int step) => (int)Math.Round(estimate.TotalMinutes / step, MidpointRounding.AwayFromZero) * step;

        static string Count(int number, string unit) => number == 1 ? $"1 {unit}" : $"{number} {unit}s";
    }
}
