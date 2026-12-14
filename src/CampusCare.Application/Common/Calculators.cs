using System.Globalization;

namespace CampusCare.Application.Common;

/// <summary>Adds SLA minutes to a start time, optionally counting only working hours.</summary>
public class SlaCalculator(SlaOptions options)
{
    private readonly HashSet<DateTime> _holidays = options.Holidays
        .Select(h => DateTime.Parse(h, CultureInfo.InvariantCulture).Date)
        .ToHashSet();

    public DateTime AddMinutes(DateTime startUtc, int minutes, bool businessHours)
    {
        if (!businessHours) return startUtc.AddMinutes(minutes);

        var dayStart = TimeSpan.FromHours(options.WorkStartHour);
        var dayEnd = TimeSpan.FromHours(options.WorkEndHour);
        var current = startUtc.AddMinutes(options.UtcOffsetMinutes); // campus local time
        var remaining = minutes;

        while (remaining > 0)
        {
            if (!IsWorkingDay(current.Date))
            {
                current = current.Date.AddDays(1) + dayStart;
                continue;
            }

            var open = current.Date + dayStart;
            var close = current.Date + dayEnd;

            if (current < open) current = open;
            if (current >= close)
            {
                current = current.Date.AddDays(1) + dayStart;
                continue;
            }

            var available = (int)Math.Ceiling((close - current).TotalMinutes);
            if (remaining <= available)
            {
                current = current.AddMinutes(remaining);
                break;
            }

            remaining -= available;
            current = current.Date.AddDays(1) + dayStart;
        }

        return current.AddMinutes(-options.UtcOffsetMinutes);
    }

    private bool IsWorkingDay(DateTime localDate) =>
        localDate.DayOfWeek != DayOfWeek.Sunday && !_holidays.Contains(localDate.Date);
}

public static class TextSimilarity
{
    private static readonly HashSet<string> StopWords = new()
    {
        "the", "an", "is", "are", "not", "in", "at", "of", "on", "to", "and", "for", "it", "my", "our",
        "this", "that", "with", "from", "has", "have", "was", "be", "please", "since", "again", "still", "very"
    };

    /// <summary>Lower-cases and replaces every non-alphanumeric character with a space.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var lowered = text.ToLowerInvariant().Replace("wi-fi", "wifi");
        return new string(lowered.Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray());
    }

    public static HashSet<string> Tokens(string? text) =>
        Normalize(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 1 && !StopWords.Contains(w))
            .ToHashSet();

    /// <summary>Jaccard similarity of the word sets (0 = nothing shared, 1 = identical).</summary>
    public static double Jaccard(string? a, string? b)
    {
        var ta = Tokens(a);
        var tb = Tokens(b);
        if (ta.Count == 0 || tb.Count == 0) return 0;
        var intersection = ta.Intersect(tb).Count();
        var union = ta.Count + tb.Count - intersection;
        return (double)intersection / union;
    }
}

public static class NetworkScore
{
    /// <summary>Quality score 0-100 combining throughput (50%), latency (30%) and packet loss (20%).</summary>
    public static double Compute(double downloadMbps, double latencyMs, double packetLossPercent)
    {
        var throughput = Math.Min(downloadMbps / 50.0, 1.0);
        var latency = 1 - Math.Min(latencyMs / 200.0, 1.0);
        var loss = 1 - Math.Min(packetLossPercent / 10.0, 1.0);
        return Math.Round(100 * (0.5 * throughput + 0.3 * latency + 0.2 * loss), 1);
    }

    public static string Classify(double score) => score >= 70 ? "Good" : score >= 40 ? "Fair" : "Weak";
}
