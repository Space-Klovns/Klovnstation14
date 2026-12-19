using Content.Shared.Mech.Components;

namespace Content.Shared.Mech.EntitySystems;

public abstract partial class SharedMechSystem
{
    /// <summary>
    ///     A mech's pilot changed. Called by <c>OnOperatorSet</c>, which owns the mech's <c>VehicleOperatorSetEvent</c>
    ///         subscription, so the server can show the new pilot the battery alert and take it from the old one.
    /// </summary>
    protected virtual void KsOnOperatorChanged(Entity<MechComponent> mech, EntityUid? oldOperator, EntityUid? newOperator)
    {
    }
}
