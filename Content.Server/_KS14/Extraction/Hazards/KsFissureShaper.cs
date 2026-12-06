using Content.Shared._KS14.Extraction.Themes.Hazards;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     The rows a fissure covers in one column of the rectangle it crosses, both ends included.
/// </summary>
public readonly record struct KsFissureSpan(int Column, int Low, int High)
{
    public int Width => High - Low + 1;
}

/// <summary>
///     Draws the outline of a fissure across a rectangle of rows and columns: pure geometry from a seeded stream, no map.
/// </summary>
/// <remarks>
///     It runs from the first column to the last, one span per column. Its middle starts in the middle three fifths
///         of the rows and steps a row aside at <see cref="KsRaidZoneBreaches.Meander"/> a column; its width wanders
///         a tile at a time between <see cref="KsRaidZoneBreaches.FissureMinWidth"/> and the most (that of a large
///         one, at <see cref="KsRaidZoneBreaches.LargeChance"/>), and it narrows to one tile at both ends. Every span
///         shares a row with the one before, so its tiles are four-way connected.
/// </remarks>
public static class KsFissureShaper
{
    /// <summary>
    ///     The share of the rows, at each side, that a fissure never starts in.
    /// </summary>
    private const float StartMargin = 0.2f;

    public static List<KsFissureSpan> Shape(
        int columnMin,
        int columnMax,
        int rowMin,
        int rowMax,
        KsRaidZoneBreaches settings,
        System.Random random)
    {
        var spans = new List<KsFissureSpan>();
        var length = columnMax - columnMin + 1;
        var height = rowMax - rowMin + 1;
        if (length <= 0 || height <= 0)
            return spans;

        var large = random.NextDouble() < settings.LargeChance;
        var maxWidth = Math.Max(1, large ? Math.Max(settings.LargeMaxWidth, settings.FissureMaxWidth) : settings.FissureMaxWidth);
        var minWidth = Math.Clamp(settings.FissureMinWidth, 1, maxWidth);

        var margin = (int) (height * StartMargin);
        var centre = random.Next(rowMin + margin, rowMax - margin + 1);
        var width = random.Next(minWidth, maxWidth + 1);

        for (var step = 0; step < length; step++)
        {
            // The last column stays under the one before, so the end is a single tile that the fissure leads to.
            if (step > 0 && step < length - 1)
            {
                if (random.NextDouble() < settings.Meander)
                    centre = Math.Clamp(centre + (random.Next(2) == 0 ? -1 : 1), rowMin, rowMax);

                width = Math.Clamp(width + random.Next(3) - 1, minWidth, maxWidth);
            }

            var taper = Math.Min(step, length - 1 - step) + 1;
            var spanWidth = Math.Min(width, taper);
            var low = Math.Max(rowMin, centre - (spanWidth - 1) / 2);
            var high = Math.Min(rowMax, low + spanWidth - 1);

            if (spans.Count > 0)
            {
                // A step aside while narrow leaves the two spans touching only at a corner: reach back to the last.
                var previous = spans[^1];
                low = Math.Min(low, previous.High);
                high = Math.Max(high, previous.Low);
            }

            spans.Add(new KsFissureSpan(columnMin + step, low, high));
        }

        return spans;
    }
}
