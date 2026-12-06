using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Hearing;
using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad;
using Content.Shared._KS14.CCVar;
using Content.Shared.NPC.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Systems;

/// <summary>
///     Who hears a disturbance (<see cref="NpcHearingComponent"/>): within its share of the sound's range, less through a
///         wall, within its hearing leash (<see cref="NpcHomeComponent.HearingLeash"/>), and only while few enough squads
///         already answer that fight. The nearest come first, so they take the places. NPCs without
///         <see cref="NpcHearingComponent"/> hear as they always have.
/// </summary>
public sealed partial class NpcSensorSystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private NpcHomeSystem _npcHomeSystem = default!;
    [Dependency] private NpcLineOfSightSystem _npcLineOfSightSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcHearingComponent> _hearingQuery = default!;
    [Dependency] private EntityQuery<NpcDisturbanceClaimComponent> _claimQuery = default!;

    /// <summary>
    ///     How recently its squad must have had contact for a listener to count as in the fight already: it answers
    ///         without taking a place, so the squads in a fight never use up the places with their own rounds.
    /// </summary>
    private static readonly TimeSpan EngagedWindow = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     An explosion is a disturbance, as a gunshot is, over a range that grows with its intensity (see
    ///         <see cref="KsCCVars.NpcExplosionHearingRange"/>). Each listener's own <see cref="NpcHearingComponent"/> then
    ///         decides how much of that it hears, as for a shot.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnExplosionQueued(ref NpcExplosionQueuedEvent args)
    {
        if (args.Epicenter.MapId == MapId.Nullspace || !_mapSystem.MapExists(args.Epicenter.MapId))
            return;

        var range = _configurationManager.GetCVar(KsCCVars.NpcExplosionHearingRange) +
            _configurationManager.GetCVar(KsCCVars.NpcExplosionHearingRangePerIntensity) * args.TotalIntensity;
        range = Math.Min(range, _configurationManager.GetCVar(KsCCVars.NpcExplosionHearingRangeMax));

        DoDisturbance(_transformSystem.ToCoordinates(args.Epicenter), range, source: args.Cause);
    }

    private readonly HashSet<Entity<NpcSensorsComponent>> _hearers = new();

    /// <summary>
    ///     Listeners that heard a disturbance and answer only if there is a place for them, with how far they are from it.
    /// </summary>
    private readonly List<(Entity<NpcSensorsComponent, NpcHearingComponent> Listener, float DistanceSquared)> _cappedHearers = new();

    private readonly List<EntityUid> _expiredClaims = new();

    /// <summary>
    ///     Whether <paramref name="listener"/> hears a disturbance at <paramref name="source"/>, one that carries
    ///         <paramref name="radius"/>, before any limit on how many answer it.
    /// </summary>
    private bool Hears(Entity<NpcSensorsComponent, NpcHearingComponent> listener,
        MapCoordinates source,
        float radius,
        out float distanceSquared)
    {
        distanceSquared = 0f;

        var listenerMapCoordinates = _transformSystem.GetMapCoordinates(listener.Owner);
        if (listenerMapCoordinates.MapId != source.MapId)
            return false;

        distanceSquared = (listenerMapCoordinates.Position - source.Position).LengthSquared();

        var reach = radius * Math.Clamp(listener.Comp2.RangeFactor, 0f, 1f);
        if (distanceSquared > reach * reach ||
            !_npcHomeSystem.IsWithinHearingLeash(listener.Owner, source))
            return false;

        var occludedReach = reach * Math.Clamp(listener.Comp2.OccludedRangeFactor, 0f, 1f);
        if (distanceSquared <= occludedReach * occludedReach)
            return true;

        // Already waiting on one from the same spot (a burst of fire): heard then, so heard now, and no ray for it. Only the
        //      same spot: one heard elsewhere says nothing about whether this one carries through a wall.
        return IsPendingFrom(listener.Comp1, source) ||
            _npcLineOfSightSystem.InLineOfSight(source, listenerMapCoordinates, reach);
    }

    /// <summary>
    ///     Tiles: how near a disturbance has to be to the one <see cref="NpcSensorsComponent"/> holds to count as from the
    ///         same spot.
    /// </summary>
    private const float SameSpotDistance = 1f;

    private bool IsPendingFrom(NpcSensorsComponent sensorsComponent, MapCoordinates source)
    {
        if (!sensorsComponent.AggregatedEffects.TryGetValue(DisturbanceCoordinatesSensorKey, out var pending) ||
            pending is not EntityCoordinates pendingCoordinates ||
            TerminatingOrDeleted(pendingCoordinates.EntityId))
            return false;

        var pendingMapCoordinates = _transformSystem.ToMapCoordinates(pendingCoordinates, logError: false);
        return pendingMapCoordinates.MapId == source.MapId &&
            (pendingMapCoordinates.Position - source.Position).LengthSquared() <= SameSpotDistance * SameSpotDistance;
    }

    /// <summary>
    ///     A live claim, as gathered for one disturbance by <see cref="GatherClaims"/>.
    /// </summary>
    private record struct LiveClaim(EntityUid ClaimUid, EntityUid ClaimantUid, float DistanceSquared);

    /// <summary>
    ///     Every live claim, with how far it is from the disturbance being heard: gathered once for it, not once per
    ///         listener, and kept up to date as listeners claim it.
    /// </summary>
    private readonly List<LiveClaim> _liveClaims = new();

    /// <summary>
    ///     How many times every claim has been gone through. For tests.
    /// </summary>
    internal int ClaimSweeps { get; private set; }

    /// <summary>
    ///     Fills <see cref="_liveClaims"/> for a disturbance at <paramref name="source"/>, removing those that ran out.
    /// </summary>
    private void GatherClaims(MapCoordinates source)
    {
        ClaimSweeps++;
        _liveClaims.Clear();
        _expiredClaims.Clear();

        var now = _gameTiming.CurTime;
        var claimEnumerator = EntityQueryEnumerator<NpcDisturbanceClaimComponent>();
        while (claimEnumerator.MoveNext(out var claimUid, out var claimComponent))
        {
            if (claimComponent.ExpiresAt <= now ||
                TerminatingOrDeleted(claimComponent.ClaimantUid) ||
                TerminatingOrDeleted(claimComponent.Coordinates.EntityId))
            {
                _expiredClaims.Add(claimUid);
                continue;
            }

            _liveClaims.Add(new LiveClaim(claimUid, claimComponent.ClaimantUid, DistanceSquared(claimComponent, source)));
        }

        foreach (var expiredUid in _expiredClaims)
        {
            RemComp<NpcDisturbanceClaimComponent>(expiredUid);
        }
    }

    /// <summary>
    ///     Whether <paramref name="listener"/> answers a fight at <paramref name="source"/>, claiming it for its squad (or
    ///         itself, on its own) if it does. One in a fight already answers without taking a place; a squad answering
    ///         this fight already answers again; a squad answering another fight does not, so as to go on counting there;
    ///         any other answers only while fewer than <see cref="NpcHearingComponent.MaxRespondingSquads"/> squads not
    ///         hostile to it answer one near there. Reads <see cref="_liveClaims"/>, gathered for this disturbance.
    /// </summary>
    private bool TryAnswer(Entity<NpcHearingComponent> listener, EntityCoordinates sourceCoordinates)
    {
        if (_npcPerceptionSystem.InCombatContact(listener.Owner) || _npcSquadSystem.IsEngaged(listener.Owner, EngagedWindow))
            return true;

        var issuerUid = _npcSquadSystem.TryGetSquad(listener.Owner, out var squadEntity) ? squadEntity.Value.Owner : listener.Owner;
        var claimRadiusSquared = listener.Comp.ClaimRadius * listener.Comp.ClaimRadius;

        var answering = 0;
        var ownClaimIndex = -1;

        for (var i = 0; i < _liveClaims.Count; i++)
        {
            var claim = _liveClaims[i];

            if (claim.ClaimUid == issuerUid)
            {
                ownClaimIndex = i;
                continue;
            }

            if (claim.DistanceSquared <= claimRadiusSquared &&
                !_npcFactionSystem.IsEntityHostile(listener.Owner, claim.ClaimantUid))
                answering++;
        }

        if (ownClaimIndex >= 0)
        {
            // Answering another fight: it keeps its place there rather than move it here, where it would stop counting.
            if (_liveClaims[ownClaimIndex].DistanceSquared > claimRadiusSquared)
                return false;
        }
        else if (answering >= listener.Comp.MaxRespondingSquads)
        {
            return false;
        }

        var ownClaimComponent = EnsureComp<NpcDisturbanceClaimComponent>(issuerUid);
        ownClaimComponent.Coordinates = _transformSystem.GetMoverCoordinates(sourceCoordinates);
        ownClaimComponent.ExpiresAt = _gameTiming.CurTime + listener.Comp.ClaimTime;
        ownClaimComponent.ClaimantUid = listener.Owner;

        // Where the disturbance is: those hearing it after this one count it.
        var ownClaim = new LiveClaim(issuerUid, listener.Owner, 0f);
        if (ownClaimIndex >= 0)
            _liveClaims[ownClaimIndex] = ownClaim;
        else
            _liveClaims.Add(ownClaim);

        return true;
    }

    private float DistanceSquared(NpcDisturbanceClaimComponent claimComponent, MapCoordinates spot)
    {
        var claimMapCoordinates = _transformSystem.ToMapCoordinates(claimComponent.Coordinates, logError: false);
        return claimMapCoordinates.MapId == spot.MapId ? (claimMapCoordinates.Position - spot.Position).LengthSquared() : float.PositiveInfinity;
    }
}
