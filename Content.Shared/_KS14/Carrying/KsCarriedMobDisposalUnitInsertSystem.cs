using Content.Shared.Disposal.Components;
using Content.Shared.Disposal.Unit;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._KS14.Carrying;

/// <summary>
///     Lets a fireman-carried mob be clicked on a disposal unit to insert it immediately, instead of the virtual
///         item swallowing the click.
/// </summary>
public sealed partial class KsCarriedMobDisposalUnitInsertSystem : EntitySystem
{
    [Dependency] private KsFiremanCarrySystem _carrySystem = default!;
    [Dependency] private SharedDisposalUnitSystem _disposalSystem = default!;
    [Dependency] private SharedPhysicsSystem _physicsSystem = default!;

    [SubscribeLocalEvent]
    private void OnCarriedMobUsedOnDisposalUnit(Entity<DisposalUnitComponent> unit, ref KsCarriedMobUsedOnTargetEvent args)
    {
        if (args.Handled)
            return;

        // A carried mob has collision off so it rides the carrier; CanInsert requires a colliding mob, so check as if
        //      it were standing, restoring the carried state if the unit refuses it.
        var collidedWhenCarried = TryComp<PhysicsComponent>(args.Carried, out var physics) && !physics.CanCollide;
        if (collidedWhenCarried)
            _physicsSystem.SetCanCollide(args.Carried, true);

        var canInsert = _disposalSystem.CanInsert(unit.Owner, unit.Comp, args.Carried);
        if (!canInsert)
        {
            if (collidedWhenCarried)
                _physicsSystem.SetCanCollide(args.Carried, false);
            return;
        }

        _carrySystem.StopCarrying(args.Carried);
        _disposalSystem.AfterInsert(unit.Owner, unit.Comp, args.Carried, args.User, doInsert: true);
        args.Handled = true;
    }
}
