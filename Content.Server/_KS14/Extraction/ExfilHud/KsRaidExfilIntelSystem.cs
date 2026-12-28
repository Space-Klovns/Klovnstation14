using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.ExfilHud;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.ExfilHud;

/// <summary>
///     Keeps what each player in a raid knows of its extraction points (<see cref="KsRaidExfilIntelComponent"/>), for
///         their exfil panel: every exit on the map gets a numbered row, but a player is told what an exit is, where it
///         is, and whether it works, only once they have come within <see cref="KsCCVars.ExtractionExfilDiscoveryRange"/> of
///         it. An exit is an extraction point, or several that are one (<see cref="KsRaidExitGroupSystem"/>) and work
///         while any of them does. Players on the hub have none, and a body its player left keeps what it had, unrefreshed. The work
///         is done a couple of times a second rather than as points change, as discovery follows where players walk.
/// </summary>
public sealed partial class KsRaidExfilIntelSystem : KsSharedRaidExfilIntelSystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private KsExtractionPointSystem _extractionPointSystem = default!;
    [Dependency] private KsRaidExitGroupSystem _exitGroupSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsRaidExfilIntelComponent> _intelQuery = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;
    private float _discoveryRangeSquared;

    // Scratch lists, cleared before each use.
    private readonly List<Point> _points = new();
    private readonly List<KsRaidExfilEntry> _entries = new();

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.ExtractionExfilDiscoveryRange,
            range => _discoveryRangeSquared = range * range, invokeImmediately: true);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;

        // Whoever left the raid map loses it. A body its player left (a disconnect, a ghost) keeps it, unrefreshed and
        //      sent to no one, so they find what they had found when they come back.
        var intelQuery = EntityQueryEnumerator<KsRaidExfilIntelComponent, TransformComponent>();
        while (intelQuery.MoveNext(out var bodyUid, out var intelComponent, out var bodyTransform))
        {
            if (bodyTransform.MapUid is not { } mapUid || !_raidMapQuery.HasComp(mapUid))
                RemCompDeferred(bodyUid, intelComponent);
        }

        // Only a player, and only on a raid map. Nobody there, the common case, costs nothing past this.
        if (Count<KsRaidMapComponent>() == 0)
            return;

        var actorQuery = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (actorQuery.MoveNext(out var bodyUid, out _, out var bodyTransform))
        {
            if (bodyTransform.MapUid is not { } mapUid || !_raidMapQuery.HasComp(mapUid))
                continue;

            Refresh(bodyUid, bodyTransform, mapUid);
        }
    }

    private void Refresh(EntityUid bodyUid, TransformComponent bodyTransform, EntityUid mapUid)
    {
        var intelComponent = EnsureComp<KsRaidExfilIntelComponent>(bodyUid);
        if (intelComponent.LifeStage > ComponentLifeStage.Running)
            return;

        // Another raid: nothing found in the last is found in this.
        if (intelComponent.MapUid != mapUid)
        {
            intelComponent.MapUid = mapUid;
            intelComponent.Discovered.Clear();
        }

        CollectPoints(mapUid);

        var bodyPosition = _transformSystem.GetWorldPosition(bodyTransform);
        _entries.Clear();
        for (var index = 0; index < _points.Count; index++)
        {
            // An exit is numbered by its first point; its others are part of it.
            if (!IsFirstOfExit(index))
                continue;

            var main = _points[index];
            var status = KsRaidExfilStatus.Closed;
            LocId? condition = null;
            var isDiscovered = false;
            for (var memberIndex = index; memberIndex < _points.Count; memberIndex++)
            {
                var member = _points[memberIndex];
                if (member.MainUid != _points[index].MainUid)
                    continue;

                isDiscovered |= intelComponent.Discovered.Contains(member.Uid)
                                || (_transformSystem.GetWorldPosition(member.Transform) - bodyPosition).LengthSquared() <= _discoveryRangeSquared;

                // As good as its best point: the statuses are listed from best to worst.
                var memberStatus = GetStatus((member.Uid, member.Component), bodyUid);
                if (memberStatus < status)
                {
                    status = memberStatus;
                    condition = memberStatus == KsRaidExfilStatus.Conditional ? member.Component.Condition : null;
                }

                if (member.Uid == member.MainUid)
                    main = member;
            }

            var number = _entries.Count + 1;
            if (!isDiscovered)
            {
                _entries.Add(new KsRaidExfilEntry(number, null, KsRaidExfilStatus.Unknown, null));
                continue;
            }

            // All of them: it stays found if one of its points is gone.
            for (var memberIndex = index; memberIndex < _points.Count; memberIndex++)
            {
                if (_points[memberIndex].MainUid == main.MainUid)
                    intelComponent.Discovered.Add(_points[memberIndex].Uid);
            }

            EntProtoId? pointPrototype = null;
            if (MetaData(main.Uid).EntityPrototype is { } prototype)
                pointPrototype = new EntProtoId(prototype.ID);

            _entries.Add(new KsRaidExfilEntry(number, pointPrototype, status, _transformSystem.GetWorldPosition(main.Transform), condition));
        }

        SetEntries((bodyUid, intelComponent), _entries);
    }

    /// <summary>
    ///     Every extraction point on the map, in a fixed order, so an exit keeps its number for the whole raid.
    /// </summary>
    private void CollectPoints(EntityUid mapUid)
    {
        _points.Clear();
        var pointQuery = EntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (pointQuery.MoveNext(out var pointUid, out var pointComponent, out var pointTransform))
        {
            if (pointTransform.MapUid != mapUid)
                continue;

            _points.Add(new Point(pointUid, pointComponent, pointTransform, _exitGroupSystem.GetMain(pointUid)));
        }

        _points.Sort(static (left, right) => left.Uid.Id.CompareTo(right.Uid.Id));
    }

    private bool IsFirstOfExit(int index)
    {
        for (var earlier = 0; earlier < index; earlier++)
        {
            if (_points[earlier].MainUid == _points[index].MainUid)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Asks the point the same question using it does, so the panel can't disagree with it.
    /// </summary>
    private KsRaidExfilStatus GetStatus(Entity<KsExtractionPointComponent> point, EntityUid bodyUid)
    {
        if (!point.Comp.Live)
            return KsRaidExfilStatus.Closed;

        if (!_extractionPointSystem.CanExtract(point, bodyUid, out _))
            return KsRaidExfilStatus.Conditional;

        return point.Comp.Reliable ? KsRaidExfilStatus.Available : KsRaidExfilStatus.Ready;
    }

    /// <param name="MainUid">
    ///     The point standing for the exit it belongs to, the same for all of that exit's points.
    /// </param>
    private readonly record struct Point(
        EntityUid Uid,
        KsExtractionPointComponent Component,
        TransformComponent Transform,
        EntityUid MainUid);
}
