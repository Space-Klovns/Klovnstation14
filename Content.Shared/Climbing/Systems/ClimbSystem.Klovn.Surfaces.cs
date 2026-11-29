using Content.Shared._KS14.Climbing;
using Content.Shared.Climbing.Components;
using Content.Shared.Climbing.Events;
using Robust.Shared.Collections;
using Robust.Shared.Physics.Events;

namespace Content.Shared.Climbing.Systems;

/// <summary>
///     Which climbables a climber stands on now (<see cref="KsClimbSurfacesComponent"/>), not just the one it climbed:
///         from a table it can walk onto the next climbable without climbing again.
/// </summary>
public sealed partial class ClimbSystem
{
    [Dependency] private EntityQuery<KsClimbSurfacesComponent> _ksClimbSurfacesQuery = default!;

    /// <summary>
    ///     Whether <paramref name="climber"/> stands on <paramref name="climbableUid"/> now, as its climb sensor finds.
    /// </summary>
    public bool KsIsClimbingOn(Entity<KsClimbSurfacesComponent?> climber, EntityUid climbableUid)
    {
        return _ksClimbSurfacesQuery.Resolve(climber.Owner, ref climber.Comp, logMissing: false) &&
               climber.Comp.Climbables.Contains(climbableUid);
    }

    [SubscribeLocalEvent]
    private void OnKsClimbStartCollide(Entity<ClimbingComponent> entity, ref StartCollideEvent args)
    {
        if (args.OurFixtureId != ClimbingFixtureName)
            return;

        KsRefreshClimbSurfaces(entity, ending: null);
    }

    // The climber's own EndCollideEvent is upstream's (OnClimbEndCollide); this is on the surfaces component, which every
    //      climber with a climbable contact to end has.
    [SubscribeLocalEvent]
    private void OnKsClimbSurfacesEndCollide(Entity<KsClimbSurfacesComponent> entity, ref EndCollideEvent args)
    {
        if (args.OurFixtureId != ClimbingFixtureName || !TryComp<ClimbingComponent>(entity, out var climbingComponent))
            return;

        KsRefreshClimbSurfaces((entity.Owner, climbingComponent), ending: (args.OtherEntity, args.OtherFixtureId));
    }

    [SubscribeLocalEvent]
    private void OnKsStartClimb(Entity<ClimbingComponent> entity, ref StartClimbEvent args)
    {
        // A body asleep doesn't update its contacts: one that stops on what it climbed would never find it touched.
        _physics.WakeBody(entity.Owner);
        KsRefreshClimbSurfaces(entity, ending: null);
    }

    [SubscribeLocalEvent]
    private void OnKsEndClimb(Entity<ClimbingComponent> entity, ref EndClimbEvent args)
    {
        KsRefreshClimbSurfaces(entity, ending: null);
    }

    /// <summary>
    ///     Rebuilds the climber's surfaces from its climb sensor's touching contacts, skipping <paramref name="ending"/>,
    ///         which an <see cref="EndCollideEvent"/> still lists.
    /// </summary>
    private void KsRefreshClimbSurfaces(Entity<ClimbingComponent> entity, (EntityUid Uid, string FixtureId)? ending)
    {
        if (_timing.ApplyingState)
            return;

        var touching = new ValueList<EntityUid>();
        if (entity.Comp.IsClimbing &&
            _fixturesQuery.TryComp(entity, out var fixturesComponent) &&
            fixturesComponent.Fixtures.TryGetValue(ClimbingFixtureName, out var sensorFixture))
        {
            foreach (var contact in sensorFixture.Contacts.Values)
            {
                if (!contact.IsTouching)
                    continue;

                var otherUid = contact.OtherEnt(entity.Owner);
                var (otherFixtureId, otherFixture) = contact.OtherFixture(entity.Owner);
                if (ending is { } end && end.Uid == otherUid && end.FixtureId == otherFixtureId)
                    continue;

                if (otherFixture.Hard && _climbableQuery.HasComp(otherUid) && !touching.Contains(otherUid))
                    touching.Add(otherUid);
            }
        }

        var surfacesComponent = _ksClimbSurfacesQuery.CompOrNull(entity);
        if (surfacesComponent == null)
        {
            if (touching.Count == 0)
                return;

            surfacesComponent = EnsureComp<KsClimbSurfacesComponent>(entity);
        }

        var climbables = surfacesComponent.Climbables;
        var same = climbables.Count == touching.Count;
        for (var i = 0; same && i < touching.Count; i++)
            same = climbables.Contains(touching[i]);

        if (same)
            return;

        climbables.Clear();
        foreach (var uid in touching)
            climbables.Add(uid);

        Dirty(entity.Owner, surfacesComponent);
        var ev = new KsClimbSurfacesChangedEvent();
        RaiseLocalEvent(entity.Owner, ref ev);
    }
}
