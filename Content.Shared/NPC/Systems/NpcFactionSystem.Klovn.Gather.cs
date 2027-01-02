// KS14: added in this fork
using System.Numerics;
using Content.Shared.NPC.Components;

namespace Content.Shared.NPC.Systems;

public sealed partial class NpcFactionSystem
{
    private readonly HashSet<Entity<NpcFactionMemberComponent>> _klovnNearbyMembers = new();
    private readonly List<Vector2> _klovnSearchCentres = new();

    private readonly HashSet<Entity<NpcFactionMemberComponent>> _ksRangeMembers = new();

    /// <summary>
    ///     Adds to <paramref name="results"/> exactly what
    ///         <see cref="GetNearbyHostiles(Entity{NpcFactionMemberComponent?, FactionExceptionComponent?}, float)"/>
    ///         yields, in the same order, without its enumerators and sets. For utility queries, whose ties and limits
    ///         go by that order. Unlike the gather below, it includes contained entities and takes the whole aggro set,
    ///         however far.
    /// </summary>
    /// <remarks>
    ///     <paramref name="results"/> is not cleared first.
    /// </remarks>
    public void KsAddNearbyHostiles(Entity<NpcFactionMemberComponent?, FactionExceptionComponent?> entity,
        float range,
        HashSet<EntityUid> results)
    {
        if (!Resolve(entity, ref entity.Comp1, false))
            return;

        Resolve(entity, ref entity.Comp2, false);

        var mapCoordinates = _xform.GetMapCoordinates(entity.Owner);
        _ksPlanetWrap.SearchCentres(mapCoordinates.MapId, mapCoordinates.Position, range, _klovnSearchCentres);

        foreach (var centre in _klovnSearchCentres)
        {
            // Cleared and refilled, a set lists its members in the order they went in, as a new one does.
            _ksRangeMembers.Clear();
            _lookup.GetEntitiesInRange(new Robust.Shared.Map.MapCoordinates(centre, mapCoordinates.MapId), range, _ksRangeMembers);

            foreach (var member in _ksRangeMembers)
            {
                if (member.Owner == entity.Owner ||
                    !AnyIn(member.Comp.Factions, entity.Comp1.HostileFactions) ||
                    AnyIn(member.Comp.Factions, entity.Comp1.Factions) ||
                    AnyIn(member.Comp.Factions, entity.Comp1.FriendlyFactions) ||
                    entity.Comp2 != null && entity.Comp2.Ignored.Contains(member.Owner))
                    continue;

                results.Add(member.Owner);
            }
        }

        if (entity.Comp2 == null)
            return;

        foreach (var hostileUid in entity.Comp2.Hostiles)
        {
            if (!entity.Comp2.Ignored.Contains(hostileUid))
                results.Add(hostileUid);
        }
    }

    /// <summary>
    ///     <see cref="GetNearbyHostiles(Entity{NpcFactionMemberComponent?, FactionExceptionComponent?}, float)"/>,
    ///         filling <paramref name="results"/> instead of building a chain of enumerators, for callers that run
    ///         it several times a second. Contained entities are left out, and so is anything in the aggro set that
    ///         is out of range, which the original does not range-check. On a wrapping planet, those just across an
    ///         edge are near too.
    /// </summary>
    /// <remarks>
    ///     <paramref name="results"/> is not cleared first.
    /// </remarks>
    public void GetNearbyHostiles(Entity<NpcFactionMemberComponent?, FactionExceptionComponent?> entity,
        float range,
        HashSet<EntityUid> results)
    {
        if (!Resolve(entity, ref entity.Comp1, false))
            return;

        var mapCoordinates = _xform.GetMapCoordinates(entity.Owner);

        // A box and a distance check rather than GetEntitiesInRange, which builds a new circle shape for every call.
        _klovnNearbyMembers.Clear();
        _ksPlanetWrap.SearchCentres(mapCoordinates.MapId, mapCoordinates.Position, range, _klovnSearchCentres);

        foreach (var centre in _klovnSearchCentres)
        {
            _lookup.GetEntitiesIntersecting(mapCoordinates.MapId,
                Box2.CenteredAround(centre, new Vector2(range * 2f, range * 2f)),
                _klovnNearbyMembers,
                LookupFlags.Approximate | LookupFlags.Uncontained);
        }

        Resolve(entity, ref entity.Comp2, false);

        foreach (var member in _klovnNearbyMembers)
        {
            // The same tests as GetNearbyFactions and IsEntityFriendly, without HashSet.Overlaps: it takes an
            //      IEnumerable, so it boxes the other set's enumerator on every call.
            // The distance last: it walks the transforms, which friends and neutrals then never pay for.
            if (member.Owner == entity.Owner ||
                !AnyIn(member.Comp.Factions, entity.Comp1.HostileFactions) ||
                AnyIn(member.Comp.Factions, entity.Comp1.Factions) ||
                AnyIn(member.Comp.Factions, entity.Comp1.FriendlyFactions) ||
                entity.Comp2 != null && entity.Comp2.Ignored.Contains(member.Owner) ||
                !_ksPlanetWrap.InRange(_xform.GetMapCoordinates(member.Owner), mapCoordinates, range))
                continue;

            results.Add(member.Owner);
        }

        if (entity.Comp2 == null)
            return;

        foreach (var hostileUid in entity.Comp2.Hostiles)
        {
            if (hostileUid == entity.Owner || entity.Comp2.Ignored.Contains(hostileUid) || TerminatingOrDeleted(hostileUid))
                continue;

            if (!_ksPlanetWrap.InRange(_xform.GetMapCoordinates(hostileUid), mapCoordinates, range))
                continue;

            results.Add(hostileUid);
        }
    }

    /// <summary>
    ///     Whether <paramref name="otherUid"/> is one <paramref name="entity"/> would fight: by the same tests as
    ///         <see cref="GetNearbyHostiles(Entity{NpcFactionMemberComponent?, FactionExceptionComponent?}, float, HashSet{EntityUid})"/>,
    ///         one at a time, without allocating.
    /// </summary>
    public bool IsEntityHostile(Entity<NpcFactionMemberComponent?, FactionExceptionComponent?> entity, EntityUid otherUid)
    {
        if (entity.Owner == otherUid)
            return false;

        Resolve(entity, ref entity.Comp2, false);

        if (entity.Comp2 != null)
        {
            if (entity.Comp2.Ignored.Contains(otherUid))
                return false;

            if (entity.Comp2.Hostiles.Contains(otherUid))
                return true;
        }

        if (!Resolve(entity, ref entity.Comp1, false) || !TryComp<NpcFactionMemberComponent>(otherUid, out var otherComponent))
            return false;

        return AnyIn(otherComponent.Factions, entity.Comp1.HostileFactions) &&
            !AnyIn(otherComponent.Factions, entity.Comp1.Factions) &&
            !AnyIn(otherComponent.Factions, entity.Comp1.FriendlyFactions);
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> has it in for <paramref name="otherUid"/> in particular, whatever their factions make
    ///         of each other (<see cref="AggroEntity"/>): retaliation, say. Unlike a faction's quarrels, that wears off.
    /// </summary>
    public bool HasAggroOn(Entity<FactionExceptionComponent?> entity, EntityUid otherUid)
    {
        return _exceptionQuery.Resolve(ref entity, logMissing: false) && entity.Comp!.Hostiles.Contains(otherUid);
    }

    private static bool AnyIn<T>(HashSet<T> items, HashSet<T> set)
    {
        foreach (var item in items)
        {
            if (set.Contains(item))
                return true;
        }

        return false;
    }
}
