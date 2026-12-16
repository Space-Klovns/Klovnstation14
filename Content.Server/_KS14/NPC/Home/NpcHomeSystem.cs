using Content.Server.NPC.Events;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Home;

/// <summary>
///     Answers where an NPC's post is and whether a spot is within its leashes (<see cref="NpcHomeComponent"/>), and holds
///         it at the edge of its chase leash. Hearing (<c>NpcSensorSystem</c>) and squad tactics ask it; it decides
///         nothing for them.
/// </summary>
public sealed partial class NpcHomeSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcHomeComponent> _homeQuery = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<NpcHomeComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.Home ??= _transformSystem.GetMoverCoordinates(entity.Owner);
    }

    /// <summary>
    ///     Walking no further out than the chase leash: once at its edge, a move to somewhere further from home is not
    ///         stepped towards, so it holds there and whatever it is shooting it goes on shooting. A move back in, or along
    ///         the edge, goes on as ever.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSteering(Entity<NpcHomeComponent> entity, ref NPCSteeringEvent args)
    {
        if (entity.Comp.ChaseLeash <= 0f ||
            entity.Comp.Away ||
            !args.Steering.CanSeek ||
            !TryGetHomeMapCoordinates(entity.Comp, out var homeMapCoordinates) ||
            homeMapCoordinates.MapId != args.Transform.MapID)
            return;

        var distanceFromHome = (args.WorldPosition - homeMapCoordinates.Position).Length();
        if (distanceFromHome < entity.Comp.ChaseLeash || TerminatingOrDeleted(args.Steering.Coordinates.EntityId))
            return;

        var destinationMapCoordinates = _transformSystem.ToMapCoordinates(args.Steering.Coordinates, logError: false);
        if (destinationMapCoordinates.MapId != homeMapCoordinates.MapId ||
            (destinationMapCoordinates.Position - homeMapCoordinates.Position).Length() <= distanceFromHome)
            return;

        // Not seeking is not enough to stop: what it wanted last tick is blended into this tick's direction, and only fades,
        //      never reaching nothing, so it would go on outward at full speed for seconds.
        args.Steering.CanSeek = false;
        Array.Clear(args.Steering.Interest);
    }

    /// <summary>
    ///     Where <paramref name="entity"/> belongs, relative to its grid. False without <see cref="NpcHomeComponent"/>, or
    ///         before it has one.
    /// </summary>
    public bool TryGetHome(Entity<NpcHomeComponent?> entity, out EntityCoordinates home)
    {
        home = default;

        if (!_homeQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            entity.Comp.Home is not { } current ||
            TerminatingOrDeleted(current.EntityId))
            return false;

        home = current;
        return true;
    }

    /// <summary>
    ///     Sets where <paramref name="entity"/> belongs, kept relative to the grid or map under
    ///         <paramref name="coordinates"/>. For whatever posts NPCs, and for tests.
    /// </summary>
    public void SetHome(Entity<NpcHomeComponent?> entity, EntityCoordinates coordinates)
    {
        if (!_homeQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        entity.Comp.Home = _transformSystem.GetMoverCoordinates(coordinates);
    }

    /// <summary>
    ///     Sends <paramref name="entity"/> away from its post on an errand, or ends the errand: while away no leash holds it
    ///         and it is not sent back to its post (<see cref="NpcHomeComponent.Away"/>).
    /// </summary>
    public void SetAway(Entity<NpcHomeComponent?> entity, bool away)
    {
        if (_homeQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            entity.Comp.Away = away;
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> is on an errand away from its post (<see cref="SetAway"/>).
    /// </summary>
    public bool IsAway(Entity<NpcHomeComponent?> entity)
    {
        return _homeQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) && entity.Comp.Away;
    }

    /// <summary>
    ///     Whether <paramref name="spot"/> is within <see cref="NpcHomeComponent.HearingLeash"/> of
    ///         <paramref name="entity"/>'s home. True with no home or no leash.
    /// </summary>
    public bool IsWithinHearingLeash(Entity<NpcHomeComponent?> entity, MapCoordinates spot)
    {
        return !_homeQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            IsWithin(entity.Comp, spot, entity.Comp.HearingLeash);
    }

    /// <summary>
    ///     Whether <paramref name="spot"/> is within <see cref="NpcHomeComponent.ChaseLeash"/> of
    ///         <paramref name="entity"/>'s home. True with no home or no leash.
    /// </summary>
    public bool IsWithinChaseLeash(Entity<NpcHomeComponent?> entity, MapCoordinates spot)
    {
        return !_homeQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            IsWithin(entity.Comp, spot, entity.Comp.ChaseLeash);
    }

    /// <summary>
    ///     <see cref="IsWithinChaseLeash(Entity{NpcHomeComponent?}, MapCoordinates)"/> for coordinates on some grid or entity.
    /// </summary>
    public bool IsWithinChaseLeash(Entity<NpcHomeComponent?> entity, EntityCoordinates spot)
    {
        return IsWithinChaseLeash(entity, ToMapCoordinates(spot));
    }

    /// <summary>
    ///     <see cref="IsWithinHearingLeash(Entity{NpcHomeComponent?}, MapCoordinates)"/> for coordinates on some grid or entity.
    /// </summary>
    public bool IsWithinHearingLeash(Entity<NpcHomeComponent?> entity, EntityCoordinates spot)
    {
        return IsWithinHearingLeash(entity, ToMapCoordinates(spot));
    }

    /// <summary>
    ///     Nowhere for coordinates on something gone, which no leash reaches.
    /// </summary>
    private MapCoordinates ToMapCoordinates(EntityCoordinates coordinates)
    {
        return TerminatingOrDeleted(coordinates.EntityId)
            ? MapCoordinates.Nullspace
            : _transformSystem.ToMapCoordinates(coordinates, logError: false);
    }

    /// <summary>
    ///     A spot on another map than home is out of reach of any leash.
    /// </summary>
    private bool IsWithin(NpcHomeComponent homeComponent, MapCoordinates spot, float leash)
    {
        if (leash <= 0f || homeComponent.Away || !TryGetHomeMapCoordinates(homeComponent, out var homeMapCoordinates))
            return true;

        return spot.MapId == homeMapCoordinates.MapId &&
            (spot.Position - homeMapCoordinates.Position).LengthSquared() <= leash * leash;
    }

    private bool TryGetHomeMapCoordinates(NpcHomeComponent homeComponent, out MapCoordinates homeMapCoordinates)
    {
        homeMapCoordinates = MapCoordinates.Nullspace;

        if (homeComponent.Home is not { } home || TerminatingOrDeleted(home.EntityId))
            return false;

        homeMapCoordinates = _transformSystem.ToMapCoordinates(home, logError: false);
        return homeMapCoordinates.MapId != MapId.Nullspace;
    }
}
