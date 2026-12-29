using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Sensors.Contacts;

/// <summary>
///     What a contact's sources add up to: which of them speaks for it, and how much of it they have earned the right to
///         show. Nothing here changes a record.
/// </summary>
public static class KsContactRules
{
    /// <summary>Emitter-class source types: the ones that file a contact as a heard EMISSION (drives designations, the emission log and the wire EmitterLive flag).</summary>
    public static bool IsEmitterClass(KsSensorType type) => type is KsSensorType.Elint or KsSensorType.Rwr or KsSensorType.Jammer;

    /// <summary>
    ///     Picks the source that dictates a contact's rendering: live sources first, then
    ///         the better tier, then (among equally-live equal-tier sources) the better
    ///         POSITION QUALITY, then the freshest. Without the quality rank a fresher own
    ///         bearing track would beat a relayed same-tier Exact source forever, so the
    ///         receiver of an ally's completed focus analysis would never show the fleet's
    ///         earned fix. A LIVE Exact source licenses the record's current truth, so
    ///         preferring it leaks nothing. For a ghost, freshest still wins outright: an
    ///         old Exact source must not license showing a fresh position that only a
    ///         Bearing source measured.
    ///     Null only for a contact with no source at all.
    /// </summary>
    public static KsSourceRecord? PickWinningSource(KsContactRecord record, KsLiveWindow window)
    {
        KsSourceRecord? winner = null;

        foreach (var source in record.Sources.Values)
        {
            if (winner == null || Outranks(source, winner, window))
                winner = source;
        }

        return winner;
    }

    private static bool Outranks(KsSourceRecord source, KsSourceRecord other, KsLiveWindow window)
    {
        var live = window.IsLive(source);
        if (live != window.IsLive(other))
            return live;

        if (!live)
            return source.LastSeen > other.LastSeen || source.LastSeen == other.LastSeen && source.Type < other.Type;

        if (source.Type != other.Type)
            return source.Type < other.Type;

        if (source.Quality != other.Quality)
            return source.Quality < other.Quality;

        return source.LastSeen > other.LastSeen;
    }

    /// <summary>
    ///     How well a console may place the contact: as its winning source does, with one earned escape. Two live bearing
    ///         tracks from far enough apart fix the target (a pure reveal; the record's truth was always there, the
    ///         sources just earned showing it).
    ///     Also what an ally must pass for a strobe to be drawn from it, so a strobe is only ever anchored at a position
    ///         the ally's own contact shows.
    /// </summary>
    public static KsPositionQuality GetShownQuality(KsContactRecord record, KsLiveWindow window)
    {
        var quality = PickWinningSource(record, window)?.Quality ?? KsPositionQuality.Exact;

        return quality == KsPositionQuality.Bearing && CanTriangulate(record, window)
            ? KsPositionQuality.Exact
            : quality;
    }

    /// <summary>
    ///     The datalink triangulation reveal: whether any two LIVE bearing tracks of this
    ///         contact, measured from distinct grids, are separated by enough parallax to
    ///         fix the target. The required separation is the stricter of the pair's
    ///         <see cref="KsSensorComponent.TriangulateMinBaseline"/> thresholds (0 = that
    ///         sensor never participates). Stale tracks never count: their frozen rays no
    ///         longer cross the target.
    /// </summary>
    private static bool CanTriangulate(KsContactRecord record, KsLiveWindow window)
    {
        List<KsSourceRecord>? candidates = null;

        foreach (var source in record.Sources.Values)
        {
            if (source.Quality != KsPositionQuality.Bearing || source.TriangulateMinBaseline <= 0f)
                continue;

            if (!window.IsLive(source))
                continue;

            candidates ??= new List<KsSourceRecord>();
            candidates.Add(source);
        }

        if (candidates == null)
            return false;

        for (var i = 0; i < candidates.Count; i++)
        {
            for (var j = i + 1; j < candidates.Count; j++)
            {
                if (HaveBaseline(candidates[i], candidates[j]))
                    return true;
            }
        }

        return false;
    }

    private static bool HaveBaseline(KsSourceRecord a, KsSourceRecord b)
    {
        // Two sensors on one grid share (nearly) one vantage point: no baseline.
        if (a.SourceGridNet == b.SourceGridNet)
            return false;

        var required = MathF.Max(a.TriangulateMinBaseline, b.TriangulateMinBaseline);
        var separation = Math.Abs(Angle.ShortestDistance(a.Bearing, b.Bearing).Degrees);

        // Opposite bearings lie along one line, just as equal ones do.
        return Math.Min(separation, 180.0 - separation) >= required;
    }

    /// <summary>
    ///     The freshest band/pattern classification any source heard for this contact.
    ///         Not sticky: it lives on the sources, and source pruning always keeps a
    ///         contact's freshest source, so a track last heard by ELINT keeps its band
    ///         until something fresher replaces the knowledge.
    /// </summary>
    public static (ProtoId<KsEmitterBandPrototype>? Band, KsEmissionPattern? Pattern) PickEmissionIdentity(KsContactRecord record)
    {
        ProtoId<KsEmitterBandPrototype>? band = null;
        KsEmissionPattern? pattern = null;
        var bandSeen = TimeSpan.MinValue;
        var patternSeen = TimeSpan.MinValue;

        foreach (var source in record.Sources.Values)
        {
            if (source.Band != null && source.LastSeen > bandSeen)
            {
                band = source.Band;
                bandSeen = source.LastSeen;
            }

            if (source.Pattern != null && source.LastSeen > patternSeen)
            {
                pattern = source.Pattern;
                patternSeen = source.LastSeen;
            }
        }

        return (band, pattern);
    }

    /// <summary>
    ///     The heard-emission strength shipped alongside an Exact fix: the freshest
    ///         emitter-class source, own sensors preferred, mirroring the strobe's
    ///         own-over-relay policy. Needs none of the strobe's
    ///         ally-position gating because only the scalar ships - nothing
    ///         positional rides along.
    /// </summary>
    public static float? PickHeardSignal(KsContactRecord record)
    {
        KsSourceRecord? best = null;

        foreach (var source in record.Sources.Values)
        {
            if (!IsEmitterClass(source.Type))
                continue;

            if (best == null
                || source.Hops < best.Hops
                || source.Hops == best.Hops && source.LastSeen > best.LastSeen)
                best = source;
        }

        return best == null ? null : QuantizeSignal(best.SignalStrength);
    }

    /// <summary>
    ///     Security invariant: the wire signal strength is quantized to quarter steps
    ///         (25/50/75/100). The raw measurement is 1 - distance/reach, and ELINT also
    ///         reveals the emitter's range readout, so a precise percentage would let the
    ///         player invert it into an accurate RANGE along the known bearing, a derived
    ///         position fix the quality gate exists to withhold. Quarter steps keep the
    ///         derived range a wide band. The raw value stays on the source record
    ///         server-side.
    /// </summary>
    public static float QuantizeSignal(float raw)
    {
        return Math.Clamp(MathF.Ceiling(raw * 4f) / 4f, 0.25f, 1f);
    }
}
