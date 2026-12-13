using Content.Shared._RMC14.Vendors;

namespace Content.Client._KS14.Vendors;

/// <summary>
///     Holds the one subscription to a vendor user's new state and re-broadcasts it as
///         <see cref="KsVendorUserStateChangedEvent"/>, so several features can follow a player's points. A fork system
///         rather than a partial of RMC's <c>CMAutomatedVendorSystem</c>: the state event is raised only because of a KS14
///         edit to <see cref="CMVendorUserComponent"/>, and this keeps its subscriber out of upstream files.
/// </summary>
public sealed partial class KsVendorUserSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnVendorUserAfterState(Entity<CMVendorUserComponent> vendorUser, ref AfterAutoHandleStateEvent args)
    {
        var ev = new KsVendorUserStateChangedEvent(vendorUser);
        RaiseLocalEvent(ref ev);
    }
}
