using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Hearing;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.NPC.Systems;
using Content.Shared.Trigger;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Systems;

public sealed partial class NpcSensorSystem : SharedNpcSensorSystem
{
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private Content.Shared._KS14.Planet.KsPlanetWrapSystem _planetWrapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private HTNSystem _htnSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;

    [Dependency] private EntityQuery<NpcSensorsComponent> _sensorsQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;

    public const string DisturbanceCoordinatesSensorKey = "__Sensor__Disturbance.TargetCoordinates";

    private readonly List<System.Numerics.Vector2> _disturbanceCentres = new();

    [SubscribeLocalEvent]
    private void OnTrigger(Entity<NpcDisturbOnTriggerComponent> entity, ref TriggerEvent args)
    {
        EntityCoordinates coordinates;
        if (entity.Comp.TargetUser)
        {
            if (args.User is not { } userUid)
                return;

            coordinates = Transform(userUid).Coordinates;
        }
        else
            coordinates = Transform(entity.Owner).Coordinates;

        DoDisturbance(coordinates, entity.Comp.Radius);
    }

    /// <summary>
    ///     Makes <paramref name="uid"/> replan on its next HTN update rather than when its plan cooldown runs out,
    ///         so fresh information is acted on straight away. This is the one way systems outside HTN tell an NPC
    ///         to rethink: sensor data, squad callouts, a target appearing or vanishing. Whether the new plan replaces the running one is
    ///         still up to the planner: the root's Sensors branch only plans while sensor data is pending, and
    ///         only wins against branches below it.
    /// </summary>
    /// <remarks>
    ///     Sleeping NPCs are left asleep. They sleep for a reason (dead, critical, player-controlled), and their
    ///         pending data waits for them either way.
    /// </remarks>
    public void RequestReplan(EntityUid uid)
    {
        if (!_htnQuery.TryComp(uid, out var htnComponent) ||
            !htnComponent.Enabled ||
            !_npcSystem.IsAwake(uid, htnComponent))
            return;

        _htnSystem.Replan(htnComponent);
    }

    public void AddEffect(Entity<NpcSensorsComponent?> entity, string key, object value)
    {
        if (!_sensorsQuery.Resolve(entity.Owner, ref entity.Comp))
            return;

        entity.Comp.AggregatedEffects[key] = value;
        RequestReplan(entity.Owner);
    }

    public void AddEffects(Entity<NpcSensorsComponent?> entity, IEnumerable<KeyValuePair<string, object>> effects)
    {
        if (!_sensorsQuery.Resolve(entity.Owner, ref entity.Comp))
            return;

        foreach (var (key, value) in effects)
            entity.Comp.AggregatedEffects[key] = value;

        RequestReplan(entity.Owner);
    }

    public override void DoDisturbance(EntityCoordinates coordinates, float radius, EntityUid? source = null)
    {
        // Nothing hears it: a gun with no gunshot sound disturbs over the sound's range, which is none. The lookup
        //      asserts on a range that is not positive, so an NPC firing one stopped the server's tick in Debug.
        if (radius <= 0f)
            return;

        var sourceMapCoordinates = _transformSystem.ToMapCoordinates(coordinates);

        // On a wrapping planet, heard across an edge as well.
        _planetWrapSystem.SearchCentres(sourceMapCoordinates.MapId, sourceMapCoordinates.Position, radius, _disturbanceCentres);

        _hearers.Clear();
        foreach (var centre in _disturbanceCentres)
        {
            _lookupSystem.GetEntitiesInRange(new MapCoordinates(centre, sourceMapCoordinates.MapId),
                radius,
                _hearers,
                LookupFlags.Approximate | LookupFlags.Sundries | LookupFlags.Dynamic | LookupFlags.Uncontained);
        }

        _cappedHearers.Clear();

        foreach (var entity in _hearers)
        {
            if (entity.Owner == source)
                continue;

            // Without hearing of its own, it hears all of it, as ever: within its hearing leash, if it was given one.
            if (!_hearingQuery.TryComp(entity.Owner, out var hearingComponent))
            {
                if (!_npcHomeSystem.IsWithinHearingLeash(entity.Owner, sourceMapCoordinates))
                    continue;

                AddEffect(entity.AsNullable(), DisturbanceCoordinatesSensorKey, coordinates);
                continue;
            }

            var listener = new Entity<NpcSensorsComponent, NpcHearingComponent>(entity.Owner, entity.Comp, hearingComponent);
            if (!Hears(listener, sourceMapCoordinates, radius, out var distanceSquared))
                continue;

            if (hearingComponent.MaxRespondingSquads > 0)
            {
                _cappedHearers.Add((listener, distanceSquared));
                continue;
            }

            AddEffect(entity.AsNullable(), DisturbanceCoordinatesSensorKey, coordinates);
        }

        if (_cappedHearers.Count == 0)
            return;

        // Nearest first, so the nearest squads take the places.
        _cappedHearers.Sort(static (first, second) => first.DistanceSquared.CompareTo(second.DistanceSquared));

        GatherClaims(sourceMapCoordinates);

        foreach (var (listener, _) in _cappedHearers)
        {
            if (TryAnswer((listener.Owner, listener.Comp2), coordinates))
                AddEffect((listener.Owner, listener.Comp1), DisturbanceCoordinatesSensorKey, coordinates);
        }

        _cappedHearers.Clear();
        _liveClaims.Clear();
    }
}
