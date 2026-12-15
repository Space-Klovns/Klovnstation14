using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Suppression;
using Content.Server._KS14.NPC.Utility;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Funnel;

/// <summary>
///     The fatal funnel: standing in a corridor one or two tiles wide with a hostile down the length of it, where nothing
///         can be sidestepped and whoever shoots first wins. Answers whether an NPC is in one, for how long, and whether the
///         hostile is in no state to shoot down it (reloading, or kept down by suppressive fire), when going on through is
///         better than going back.
/// </summary>
/// <remarks>
///     The answer is worked out when asked and kept for <see cref="NpcFunnelComponent.CacheDuration"/>, as planning asks
///         more than once a tick.
/// </remarks>
public sealed partial class NpcFunnelSystem : EntitySystem
{
    /// <summary>
    ///     As far as a shot down the lane is looked for, as <c>LineOfFirePrecondition</c> does.
    /// </summary>
    private const float LineOfFireRange = 64f;

    [Dependency] private NpcSquadCoverSystem _npcSquadCoverSystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    [Dependency] private EntityQuery<NpcFunnelComponent> _funnelQuery = default!;

    /// <summary>
    ///     Whether the floor from <paramref name="from"/> towards <paramref name="threat"/>, as far as
    ///         <paramref name="reach"/> tiles, is a narrow corridor as <paramref name="walkerUid"/> walks it. Geometry
    ///         only: nothing is said of anyone seeing down it. False when they are on different grids, or no more than
    ///         a tile apart.
    /// </summary>
    public bool IsLaneNarrow(EntityUid walkerUid, EntityCoordinates from, EntityCoordinates threat, int maxWidth, float reach)
    {
        NpcSquadCoverSystem.RoomAnalysis? analysis = null;
        return IsLaneNarrow(walkerUid, from, threat, maxWidth, reach, ref analysis);
    }

    /// <summary>
    ///     As <see cref="IsLaneNarrow(EntityUid, EntityCoordinates, EntityCoordinates, int, float)"/>, reusing
    ///         <paramref name="analysis"/>'s tile classification across candidates on the same grid.
    /// </summary>
    private bool IsLaneNarrow(EntityUid walkerUid,
        EntityCoordinates from,
        EntityCoordinates threat,
        int maxWidth,
        float reach,
        ref NpcSquadCoverSystem.RoomAnalysis? analysis)
    {
        if (!_npcGridSystem.TryGetGridTile(from, out var grid, out var fromTile) ||
            !_npcGridSystem.TryGetGridTile(threat, out var threatGrid, out var threatTile) ||
            grid.Owner != threatGrid.Owner)
            return false;

        var delta = threatTile - fromTile;
        var length = MathF.Max(Math.Abs(delta.X), Math.Abs(delta.Y));
        if (length < 2f)
            return false;

        var shorten = MathF.Min(1f, reach / length);
        var endTile = fromTile + new Vector2i((int) MathF.Round(delta.X * shorten), (int) MathF.Round(delta.Y * shorten));

        if (analysis is null || analysis.Grid.Owner != grid.Owner)
            analysis = _npcSquadCoverSystem.CreateAnalysis(walkerUid, grid);

        return _npcSquadCoverSystem.IsLaneNarrow(analysis, fromTile, endTile, maxWidth);
    }

    /// <summary>
    ///     Whether <paramref name="walkerUid"/> is in a funnel against <paramref name="targetUid"/>: the lane towards it
    ///         is narrow, and it has a shot down it. Without the component, never.
    /// </summary>
    public bool IsInFunnel(EntityUid walkerUid, EntityUid targetUid)
    {
        return Refresh(walkerUid, targetUid, out _);
    }

    /// <summary>
    ///     Whether it has been in a funnel against <paramref name="targetUid"/> for at least
    ///         <see cref="NpcFunnelComponent.MinTimeInFunnel"/>.
    /// </summary>
    public bool HasSettledInFunnel(EntityUid walkerUid, EntityUid targetUid)
    {
        return Refresh(walkerUid, targetUid, out var component) &&
               _gameTiming.CurTime - component!.InFunnelSince >= component.MinTimeInFunnel;
    }

    /// <summary>
    ///     Whether standing at <paramref name="candidate"/> would be in the narrow lane of the hostile at
    ///         <paramref name="threat"/>, by <paramref name="walkerUid"/>'s own settings. Geometry only, for scoring spots.
    /// </summary>
    public bool IsInLane(EntityUid walkerUid, EntityCoordinates candidate, EntityCoordinates threat)
    {
        NpcSquadCoverSystem.RoomAnalysis? analysis = null;
        return IsInLane(walkerUid, candidate, threat, ref analysis);
    }

    /// <summary>
    ///     As <see cref="IsInLane(EntityUid, EntityCoordinates, EntityCoordinates)"/>, reusing <paramref name="analysis"/>
    ///         across candidates on the same grid, as a tactical position search scores many.
    /// </summary>
    internal bool IsInLane(EntityUid walkerUid,
        EntityCoordinates candidate,
        EntityCoordinates threat,
        ref NpcSquadCoverSystem.RoomAnalysis? analysis)
    {
        return _funnelQuery.TryComp(walkerUid, out var component) &&
               IsLaneNarrow(walkerUid, candidate, threat, component.MaxWidth, component.Reach, ref analysis);
    }

    private bool Refresh(EntityUid walkerUid, EntityUid targetUid, out NpcFunnelComponent? component)
    {
        if (!_funnelQuery.TryComp(walkerUid, out component))
            return false;

        var now = _gameTiming.CurTime;
        if (component.CheckedTarget == targetUid && now - component.CheckedAt < component.CacheDuration)
            return component.InFunnel;

        var inFunnel = IsLaneNarrow(walkerUid,
                Transform(walkerUid).Coordinates,
                Transform(targetUid).Coordinates,
                component.MaxWidth,
                component.Reach) &&
            _npcLineOfFireSystem.HasLineOfFire(walkerUid, targetUid, LineOfFireRange);

        if (inFunnel && (!component.InFunnel || component.CheckedTarget != targetUid))
            component.InFunnelSince = now;

        component.InFunnel = inFunnel;
        component.CheckedTarget = targetUid;
        component.CheckedAt = now;
        return inFunnel;
    }

    /// <summary>
    ///     Whether the hostile is in no state to shoot back down the lane: a gun in its hands that is empty, or someone
    ///         is firing at it to keep its head down.
    /// </summary>
    public bool IsPushContext(EntityUid targetUid)
    {
        if (_gunSystem.TryGetGun(targetUid, out var gun) && _gunSystem.GetAmmoCount(gun.Owner) == 0)
            return true;

        var now = _gameTiming.CurTime;
        var query = EntityQueryEnumerator<NpcSuppressiveFireComponent>();
        while (query.MoveNext(out var component))
        {
            if (component.TargetUid == targetUid && component.EndTime > now)
                return true;
        }

        return false;
    }
}
