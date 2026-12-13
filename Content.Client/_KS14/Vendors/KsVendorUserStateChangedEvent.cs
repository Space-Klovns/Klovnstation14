using Content.Shared._RMC14.Vendors;

namespace Content.Client._KS14.Vendors;

/// <summary>
///     Broadcast on the client after a vendor user's state arrives from the server (points, choices, take-alls), for
///         anything that shows them. Subscribe to this, not to the component's <c>AfterAutoHandleStateEvent</c>: only
///         one system may hold that pair, <see cref="KsVendorUserSystem"/>.
/// </summary>
[ByRefEvent]
public readonly record struct KsVendorUserStateChangedEvent(Entity<CMVendorUserComponent> VendorUser);
