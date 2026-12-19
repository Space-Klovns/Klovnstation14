using Content.Shared.Hands.Components;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Klovnmed.OrganHeldItem;

/// <summary>
///     On an organ that is an item standing in for a hand, or for the arm that holds it, as a chainsaw for an arm. While
///         attached it gives its body the hand <see cref="HandID"/>, which holds an unremoveable virtual item standing
///         for it and nothing else. A melee weapon is the weapon that hand attacks with, wielded if it can be; food is
///         eaten from it, or fed to someone.
/// </summary>
/// <remarks>
///     It gives the hand itself, as <c>HandOrgan</c> would, because it is also added to items at runtime
///         (<see cref="ItemLimb.KsSharedItemLimbSystem"/>) and <c>HandOrgan</c>'s fields aren't networked.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsOrganHeldItemSystem), typeof(ItemLimb.KsSharedItemLimbSystem))]
public sealed partial class KsOrganHeldItemComponent : Component
{
    /// <summary>
    ///     ID of the hand it gives its body.
    /// </summary>
    [DataField(required: true), AutoNetworkedField]
    public string HandID = string.Empty;

    /// <summary>
    ///     Which side the hand is on.
    /// </summary>
    [DataField(required: true), AutoNetworkedField]
    public HandLocation Location;

    /// <summary>
    ///     Whether it counts as wielded while attached, if it can be wielded: it is held as firmly as anything can be.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Wielded = true;
}
