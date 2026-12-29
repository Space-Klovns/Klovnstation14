using System.Numerics;
using Content.Shared._KS14.Sensors;
using Content.Shared._KS14.Sensors.Prototypes;
using Content.Shared.Localizations;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Shuttles.UI;

/// <summary>
///     The words the radar shows about a contact, in this client's language: name, position, age, sources and intel
///         readouts. What can be is composed once per state push instead of every frame. Where and how the text is drawn
///         is <see cref="KsContactLabels"/>' and <see cref="KsContactTooltip"/>'s business.
/// </summary>
public sealed class KsContactText(
    IPrototypeManager prototypeManager,
    ILocalizationManager localizationManager,
    ContentLocalizationManager contentLocalizationManager)
{
    // Session-constant strings, resolved once instead of per frame.
    private readonly string _unknownText = Loc.GetString("ks-sensor-contact-unknown");
    public readonly string LiveText = Loc.GetString("ks-sensor-contact-live");

    private List<(KsSensorIntelPrototype Proto, string Label)>? _intelRoster;

    /// <summary>Readout lines per contact, composed once per push: labels and values only change when a state lands, so composing in Draw was per-frame churn for identical text.</summary>
    private readonly Dictionary<NetEntity, List<(KsContactDetail Detail, bool HasValue, string Text)>> _rosterLines = new();

    /// <summary>
    ///     Coords+range memo keyed on the printed integers (range also moves with own
    ///         ship), so the Fluent format only runs when a digit ticks. Cleared per push.
    /// </summary>
    private readonly Dictionary<NetEntity, (string X, string Y, string R, string Text)> _positionCache = new();

    /// <summary>The radar's own centre in world space, which contacts' ranges are measured from.</summary>
    public Vector2 RangeOrigin { get; set; }

    /// <summary>Takes one state push's contacts.</summary>
    public void Update(List<KsSensorContactState>? contacts)
    {
        _positionCache.Clear();
        _rosterLines.Clear();

        if (contacts == null)
            return;

        var noValue = Loc.GetString("ks-sensor-intel-no-value");
        foreach (var contact in contacts)
        {
            if (ComposeRosterLines(contact, noValue) is { } lines)
                _rosterLines[contact.Grid] = lines;
        }
    }

    /// <summary>An intel readout as this client reads it.</summary>
    public string Readout(KsIntelReadout readout) => readout.Format(localizationManager);

    /// <summary>A sensor's name as this client reads it.</summary>
    public string SensorName(KsSensorName sensorName) => sensorName.Format(prototypeManager, contentLocalizationManager);

    public string Name(KsSensorContactState contact) => contact.Name ?? _unknownText;

    public string Bearing(KsBearingLine strobe)
    {
        return Loc.GetString("ks-sensor-contact-bearing", ("deg", $"{KsBearingPlot.CompassDegrees(strobe.Bearing):000}"));
    }

    public string LastSeen(KsSensorContactState contact, TimeSpan curTime)
    {
        var seconds = (int)Math.Max(0, (curTime - contact.LastSeen).TotalSeconds);
        return Loc.GetString("ks-sensor-contact-last-seen", ("seconds", seconds));
    }

    /// <summary>One line of the tooltip's attribution: which sensor on which ship saw the contact, and how many datalink hops away.</summary>
    public string SourceLine(KsContactSource source)
    {
        var line = Loc.GetString("ks-sensor-contact-source-line", ("sensor", SensorName(source.SensorName)), ("grid", source.SourceGridName ?? _unknownText));
        if (source.Hops > 0)
            line += " " + Loc.GetString("ks-sensor-contact-hops", ("hops", source.Hops));

        return line;
    }

    /// <summary>
    ///     A contact's map coordinates and its range from <see cref="RangeOrigin"/>, for
    ///         the contact label and hover tooltip. For a memory ghost this reads as
    ///         where the target <em>was</em>.
    /// </summary>
    public string PositionAndRange(KsSensorContactState contact, TimeSpan curTime)
    {
        // Dead-reckoned, matching the drawn blip, so coords and range tick smoothly
        // instead of stepping on the sensor cadence.
        var estimatedPosition = contact.EstimatedPosition(curTime);
        var range = (estimatedPosition - RangeOrigin).Length();

        var x = $"{estimatedPosition.X:0}";
        var y = $"{estimatedPosition.Y:0}";
        var r = $"{range:0}";
        if (_positionCache.TryGetValue(contact.Grid, out var cached)
            && cached.X == x && cached.Y == y && cached.R == r)
        {
            return cached.Text;
        }

        var text = Loc.GetString("ks-sensor-contact-pos-range", ("x", x), ("y", y), ("range", r));
        _positionCache[contact.Grid] = (x, y, r, text);
        return text;
    }

    /// <summary>The contact's readout lines, each with the detail level it takes to show it. Null when it has none.</summary>
    public List<(KsContactDetail Detail, bool HasValue, string Text)>? RosterLines(KsSensorContactState contact)
    {
        return _rosterLines.GetValueOrDefault(contact.Grid);
    }

    /// <summary>
    ///     The full roster, not only detected lines: labels are a fixed panel, so an
    ///         unresolved quantity reads as a dimmed blank slot instead of dropping its
    ///         row and shifting the stack; AlwaysShowLabel off means value-only.
    /// </summary>
    private List<(KsContactDetail Detail, bool HasValue, string Text)>? ComposeRosterLines(KsSensorContactState contact, string noValue)
    {
        List<(KsContactDetail Detail, bool HasValue, string Text)>? lines = null;

        foreach (var (proto, label) in IntelRoster())
        {
            var value = FindReadout(contact, proto);
            if (value == null && !proto.AlwaysShowLabel)
                continue;

            lines ??= new();
            lines.Add((proto.Detail, value != null, $"{label}: {value ?? noValue}"));
        }

        return lines;
    }

    private string? FindReadout(KsSensorContactState contact, KsSensorIntelPrototype proto)
    {
        foreach (var (intelId, readout) in contact.Intel)
        {
            if (intelId.Id == proto.ID)
                return Readout(readout);
        }

        return null;
    }

    /// <summary>
    ///     The fixed roster of readout labels drawn on every contact panel, ordered
    ///         exactly as the server orders a contact's own readouts (by Order, then id),
    ///         each with its localized label. Cached: the prototype set and its labels do
    ///         not change mid round.
    /// </summary>
    private List<(KsSensorIntelPrototype Proto, string Label)> IntelRoster()
    {
        if (_intelRoster != null)
            return _intelRoster;

        _intelRoster = new List<(KsSensorIntelPrototype, string)>();
        foreach (var proto in prototypeManager.EnumeratePrototypes<KsSensorIntelPrototype>())
            _intelRoster.Add((proto, Loc.GetString(proto.Label)));

        _intelRoster.Sort((a, b) =>
            a.Proto.Order != b.Proto.Order ? a.Proto.Order.CompareTo(b.Proto.Order) : string.CompareOrdinal(a.Proto.ID, b.Proto.ID));

        return _intelRoster;
    }
}
