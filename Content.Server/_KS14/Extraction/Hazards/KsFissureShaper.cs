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
///         one, at <see cref="KsRaidZoneBreaches.LargeChance"/>), and it narrows to one tile at both ends. Then its
///         sides are notched one at a time (<see cref="KsRaidZoneBreaches.Ragged"/>), so even a short one is no slot.
///         Every span
///         shares a row with the one before, so its tiles are four-way connected.
/// </remarks>
public static class KsFissureShaper
{
    /// <summary>
    ///     The share of the rows, at each side, that a fissure never starts in.
    /// </summary>
    private const float StartMargin = 0.2f;

    /// <summary>
    ///     The shortest fissure, and the fewest rows, that is always notched: shorter, its middle is one span; fewer, a
    ///         notch has nowhere to go.
    /// </summary>
    private const int MinRoughLength = 4;

    private const int MinRoughRows = 3;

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

        Roughen(spans, rowMin, rowMax, minWidth, maxWidth, settings.Ragged, random);
        return spans;
    }

    /// <summary>
    ///     Notches the fissure's sides one at a time (<see cref="KsRaidZoneBreaches.Ragged"/>): the walk above moves
    ///         both sides together, which across a short room leaves a straight-sided slot. Its ends stay one tile.
    /// </summary>
    private static void Roughen(List<KsFissureSpan> spans, int rowMin, int rowMax, int minWidth, int maxWidth, float ragged, System.Random random)
    {
        if (ragged <= 0f || spans.Count < 3)
            return;

        for (var index = 1; index < spans.Count - 1; index++)
        {
            if (random.NextDouble() < ragged)
                TryNotch(spans, index, rowMin, rowMax, minWidth, maxWidth, random);
        }

        // However short and however the rolls fell, not a rectangle with tapered ends.
        if (spans.Count < MinRoughLength || rowMax - rowMin + 1 < MinRoughRows || !IsPlain(spans))
            return;

        var interior = spans.Count - 2;
        var first = random.Next(interior);
        for (var tries = 0; tries < interior; tries++)
        {
            if (TryNotch(spans, 1 + (first + tries) % interior, rowMin, rowMax, minWidth, maxWidth, random))
                return;
        }
    }

    /// <summary>
    ///     Every span between the two ends covers the same rows.
    /// </summary>
    private static bool IsPlain(List<KsFissureSpan> spans)
    {
        for (var index = 2; index < spans.Count - 1; index++)
        {
            if (spans[index].Low != spans[1].Low || spans[index].High != spans[1].High)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Moves one side of the span at <paramref name="index"/> a row in or out, the first of the four that keeps it
    ///         inside the rows, within its widths (no narrower than its taper allows, no wider than one past the most,
    ///         as a step aside may already be) and sharing a row with both its neighbours.
    /// </summary>
    private static bool TryNotch(List<KsFissureSpan> spans, int index, int rowMin, int rowMax, int minWidth, int maxWidth, System.Random random)
    {
        var span = spans[index];
        var taper = Math.Min(index, spans.Count - 1 - index) + 1;
        var leastWidth = Math.Max(1, Math.Min(minWidth, taper));
        var first = random.Next(4);
        for (var tries = 0; tries < 4; tries++)
        {
            var option = (first + tries) % 4;
            var lowSide = option < 2;
            var outward = option % 2 == 0;
            var low = lowSide ? span.Low + (outward ? -1 : 1) : span.Low;
            var high = lowSide ? span.High : span.High + (outward ? 1 : -1);
            var width = high - low + 1;
            if (low < rowMin || high > rowMax || width < leastWidth || width > maxWidth + 1
                || !SharesRow(low, high, spans[index - 1]) || !SharesRow(low, high, spans[index + 1]))
            {
                continue;
            }

            spans[index] = span with { Low = low, High = high };
            return true;
        }

        return false;
    }

    private static bool SharesRow(int low, int high, KsFissureSpan other)
    {
        return low <= other.High && other.Low <= high;
    }
}
