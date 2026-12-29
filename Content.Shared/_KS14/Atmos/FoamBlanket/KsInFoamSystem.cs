using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared._KS14.Atmos.Flammable;
using Content.Shared.Atmos.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.Atmos.FoamBlanket;

/// <summary>
///     Keeps track of what touches a foam blanket (<see cref="KsInFoamComponent"/>), and keeps it from burning while the
///         blanket protects it.
/// </summary>
public sealed partial class KsInFoamSystem : EntitySystem
{
    [Dependency] private KsSharedFoamBlanketSystem _foamBlanketSystem = default!;
    [Dependency] private KsSharedFoamSmotherSystem _foamSmotherSystem = default!;
    [Dependency] private SharedChemicalFireSystem _chemicalFireSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;

    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<FlammableComponent> _flammableQuery = default!;
    [Dependency] private EntityQuery<KsFoamBlanketComponent> _blanketQuery = default!;
    [Dependency] private EntityQuery<KsInFoamComponent> _inFoamQuery = default!;

    private readonly List<EntityUid> _releasedOccupants = [];

    /// <summary>
    ///     Something flammable that touches an active blanket is in foam until it touches none.
    /// </summary>
    /// <remarks>
    ///     Any of its fixtures counts, not only hard ones as for the step trigger: a flammable entity's own
    ///         <c>flammable</c> fixture is non-hard, and is what an item lying in the foam touches it with.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnStartCollide(Entity<KsFoamBlanketComponent> entity, ref StartCollideEvent args)
    {
        var otherUid = args.OtherEntity;
        if (!_foamBlanketSystem.IsActive(entity) || !_flammableQuery.HasComp(otherUid) || TerminatingOrDeleted(otherUid))
            return;

        EnsureComp<KsInFoamComponent>(otherUid).Blankets.Add(entity.Owner);
    }

    /// <summary>
    ///     Leaving a blanket, which for something touching it with several fixtures is when the last of them stops.
    /// </summary>
    /// <remarks>
    ///     Also raised when the contact is destroyed with the blanket still touching, as it is when either entity
    ///         is deleted or stops colliding (<c>SharedPhysicsSystem.DestroyContact</c>). Removing the component
    ///         here touches no contacts, so it is safe even inside the client's state reset.
    /// </remarks>
    [SubscribeLocalEvent]
    private void OnEndCollide(Entity<KsFoamBlanketComponent> entity, ref EndCollideEvent args)
    {
        var otherUid = args.OtherEntity;
        if (!_inFoamQuery.TryComp(otherUid, out var inFoamComponent) ||
            !inFoamComponent.Blankets.Contains(entity.Owner) ||
            IsTouching(otherUid, entity.Owner))
            return;

        LeaveBlanket((otherUid, inFoamComponent), entity.Owner);
    }

    /// <summary>
    ///     Whether any of the entity's contacts, other than ones being destroyed, is touching the blanket.
    /// </summary>
    private bool IsTouching(EntityUid uid, EntityUid blanketUid)
    {
        var contacts = _physicsSystem.GetContacts(uid);
        while (contacts.MoveNext(out var contact))
        {
            if (contact.IsTouching && (contact.EntityA == blanketUid || contact.EntityB == blanketUid))
                return true;
        }

        return false;
    }

    private void LeaveBlanket(Entity<KsInFoamComponent> entity, EntityUid blanketUid)
    {
        if (!entity.Comp.Blankets.Remove(blanketUid) || entity.Comp.Blankets.Count > 0)
            return;

        RemComp(entity.Owner, entity.Comp);
    }

    /// <summary>
    ///     Takes a blanket that has stopped acting out of everything in foam because of it, whether or not they still
    ///         touch it.
    /// </summary>
    public void ReleaseOccupants(EntityUid blanketUid)
    {
        // Without fixtures nothing ever touched it, and the physics system cannot list the contacts of what has none.
        if (!_fixturesQuery.HasComp(blanketUid))
            return;

        // Including contacts being destroyed: this can run while the blanket is being deleted, part way through.
        _releasedOccupants.Clear();
        var contacts = _physicsSystem.GetContacts(blanketUid, includeDeleting: true);
        while (contacts.MoveNext(out var contact))
            _releasedOccupants.Add(contact.EntityA == blanketUid ? contact.EntityB : contact.EntityA);

        // Collected first: removing a component while walking the contacts is not something to rely on.
        foreach (var occupantUid in _releasedOccupants)
        {
            if (_inFoamQuery.TryComp(occupantUid, out var inFoamComponent))
                LeaveBlanket((occupantUid, inFoamComponent), blanketUid);
        }

        _releasedOccupants.Clear();
    }

    /// <summary>
    ///     Nothing that can be put out catches fire, or keeps burning, while it is in foam, unless the air over the foam
    ///         is too hot for it (<see cref="KsSharedFoamSmotherSystem.ProtectsOccupants"/>), or a chemfire still burns on its tile
    ///         (<see cref="HasChemicalFire"/>).
    /// </summary>
    [SubscribeLocalEvent]
    private void OnInFoamBurnAttempt(Entity<KsInFoamComponent> entity, ref KsBurnAttemptEvent args)
    {
        if (args.Cancelled ||
            !_flammableQuery.TryComp(entity, out var flammableComponent) ||
            !flammableComponent.CanExtinguish)
            return;

        // Checked rather than trusted: a blanket that went without its occupants hearing of it must not keep them out.
        foreach (var blanketUid in entity.Comp.Blankets)
        {
            if (!_blanketQuery.TryComp(blanketUid, out var blanketComponent) ||
                !_foamBlanketSystem.IsActive((blanketUid, blanketComponent)) ||
                !_foamSmotherSystem.ProtectsOccupants((blanketUid, blanketComponent)) ||
                HasChemicalFire((blanketUid, blanketComponent)))
                continue;

            args.Cancel();
            return;
        }
    }

    /// <summary>
    ///     Whether any chemfire burns on the blanket's tile, of any kind. Foam can't keep what stands in a fire from
    ///         burning: until every chemfire there is out, whether the foam is smothering it, fighting it or can't touch it,
    ///         the blanket protects nothing.
    /// </summary>
    private bool HasChemicalFire(Entity<KsFoamBlanketComponent> blanket)
    {
        return blanket.Comp.LocalGridUid is { } gridUid &&
            _chemicalFireSystem.GetTileChemicalFires((gridUid, null), blanket.Comp.LocalTile) is { Fires.Count: > 0 };
    }
}
