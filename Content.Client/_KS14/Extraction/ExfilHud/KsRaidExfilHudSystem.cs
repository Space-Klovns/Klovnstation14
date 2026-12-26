using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.ExfilHud;
using Content.Shared._KS14.Extraction.Purge;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared.Localizations;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Extraction.ExfilHud;

/// <summary>
///     What the exfil panel shows, worked out from what the server told the local player (<see cref="KsRaidExfilIntelComponent"/>)
///         and from the clock of the map they stand on (<see cref="KsRaidPurgeClockComponent"/>, for the pulse timer; <see cref="KsRaidOverrideNoticeComponent"/>, for the alert).
///         Rows are made again only when the server's change, and in the player's language; the timer follows the
///         frame. Null view: the local player is not in a raid, and there is no panel.
/// </summary>
public sealed partial class KsRaidExfilHudSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IEyeManager _eyeManager = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private ContentLocalizationManager _contentLocalizationManager = default!;
    [Dependency] private EntityQuery<KsRaidExfilIntelComponent> _intelQuery = default!;
    [Dependency] private EntityQuery<KsRaidPurgeClockComponent> _clockQuery = default!;
    [Dependency] private EntityQuery<KsRaidOverrideNoticeComponent> _overrideNoticeQuery = default!;

    private static readonly LocId UnknownNameMessage = "ks-exfil-hud-name-unknown";
    private static readonly LocId UnknownStatusMessage = "ks-exfil-hud-status-unknown";
    private static readonly LocId AvailableMessage = "ks-exfil-hud-status-available";
    private static readonly LocId ReadyMessage = "ks-exfil-hud-status-ready";
    private static readonly LocId ConditionalMessage = "ks-exfil-hud-status-conditional";
    private static readonly LocId ClosedMessage = "ks-exfil-hud-status-closed";

    private List<KsRaidExfilEntry> _seenEntries = new();
    private List<KsRaidExfilRow> _rows = new();
    private bool _rowsStale = true;
    private int _revision;

    /// <summary>
    ///     The state of the panel, or false where the local player is not in a raid.
    /// </summary>
    public bool TryGetView(out KsRaidExfilHudView view)
    {
        view = default;
        if (_playerManager.LocalEntity is not { } localUid
            || !_intelQuery.TryComp(localUid, out var intelComponent)
            || Transform(localUid).MapUid is not { } mapUid)
        {
            return false;
        }

        if (_rowsStale)
        {
            _rows = intelComponent.Entries.Select(MakeRow).ToList();
            _rowsStale = false;
        }

        TimeSpan? pulseRemaining = null;
        var purging = false;
        if (_clockQuery.TryComp(mapUid, out var clockComponent))
        {
            pulseRemaining = clockComponent.EndTime - (_gameTiming.CurTime + _gameTiming.TickRemainder);
            purging = clockComponent.Purging || pulseRemaining <= TimeSpan.Zero;
        }

        view = new KsRaidExfilHudView(
            _rows,
            _revision,
            mapUid,
            _transformSystem.GetWorldPosition(localUid),
            _eyeManager.CurrentEye.Rotation,
            pulseRemaining,
            purging,
            _overrideNoticeQuery.CompOrNull(mapUid)?.Stage ?? KsRaidResonatorControlStage.Idle);
        return true;
    }

    /// <summary>
    ///     The server's rows changed: the panel is told, by a new revision, and the rows are made again.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnHandleState(Entity<KsRaidExfilIntelComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        if (entity.Comp.Entries.SequenceEqual(_seenEntries))
            return;

        _seenEntries = new List<KsRaidExfilEntry>(entity.Comp.Entries);
        _rowsStale = true;
        _revision++;
    }

    /// <summary>
    ///     The rows are gone (the player left the raid): forget them, so the next raid's are made afresh even where
    ///         they read the same as these, and no row of this raid shows in the next.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRemove(Entity<KsRaidExfilIntelComponent> entity, ref ComponentRemove args)
    {
        _seenEntries.Clear();
        _rows.Clear();
        _rowsStale = true;
        _revision++;
    }

    private KsRaidExfilRow MakeRow(KsRaidExfilEntry entry)
    {
        var number = entry.Number.ToString("D2");
        if (entry.Point is not { } pointId || !ProtoMan.TryIndex(pointId, out var prototype))
            return new KsRaidExfilRow(number, Loc.GetString(UnknownNameMessage), Loc.GetString(UnknownStatusMessage), KsRaidExfilStatus.Unknown, null);

        var name = _contentLocalizationManager.GetLocalizedPrototypeName(prototype);
        var status = entry.Status switch
        {
            KsRaidExfilStatus.Available => Loc.GetString(AvailableMessage),
            KsRaidExfilStatus.Ready => Loc.GetString(ReadyMessage),
            KsRaidExfilStatus.Conditional => GetCondition(prototype) ?? Loc.GetString(ConditionalMessage),
            KsRaidExfilStatus.Closed => Loc.GetString(ClosedMessage),
            _ => Loc.GetString(UnknownStatusMessage),
        };

        return new KsRaidExfilRow(number, name, status, entry.Status, entry.Position);
    }

    /// <summary>
    ///     What the kind of point asks, in words, from its prototype; null for one that asks nothing.
    /// </summary>
    private string? GetCondition(EntityPrototype prototype)
    {
        return prototype.TryComp<KsExtractionPointComponent>(out var pointComponent, Factory) && pointComponent.Condition is { } condition
            ? Loc.GetString(condition)
            : null;
    }
}

/// <summary>
///     The panel's state for a frame. <paramref name="Revision"/> changes whenever the server's rows did;
///         where the player is, and how their view is turned, are this frame's.
/// </summary>
public readonly record struct KsRaidExfilHudView(
    IReadOnlyList<KsRaidExfilRow> Rows,
    int Revision,
    EntityUid MapUid,
    Vector2 ViewerPosition,
    Angle EyeRotation,
    TimeSpan? PulseRemaining,
    bool Purging,
    KsRaidResonatorControlStage OverrideStage = KsRaidResonatorControlStage.Idle);

/// <summary>
///     One row of the panel, as text, in the player's language, and where the exit is on the map, if they found it.
/// </summary>
public readonly record struct KsRaidExfilRow(string Number, string Name, string Status, KsRaidExfilStatus State, Vector2? Position);
