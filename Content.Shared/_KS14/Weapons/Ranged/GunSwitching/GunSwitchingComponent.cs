using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Weapons.Ranged.GunSwitching;

[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
[Access(typeof(GunSwitchingSystem))]
public sealed partial class GunSwitchingComponent : Component
{
    /// <summary>
    ///     The ID of the itemslot-container that contains <see cref="SelectedUid"/>.
    ///         Null if nothing is switched to.
    /// </summary>
    [DataField, AutoNetworkedField]
    public string? SelectedSlotId = null;

    /// <summary>
    ///     Points to the entity contained in the itemslot-container by the ID of
    ///         <see cref="SelectedSlotId"/>. Null if nothing is switched to.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? SelectedUid = null;

    /// <summary>
    ///     Locale text shown to users as the name of the alt-verb that switches
    ///         guns, injected with `$gun` being the entity that is to be switched to.
    /// </summary>
    [DataField]
    public LocId SwitchMessage = "ks-gunswitching-message-default";

    /// <summary>
    ///     List of IDs of itemslot-containers that may exist on this entity, which can be
    ///         selected as the switched gun. Slots can only be picked if the container exists and is filled.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public List<string> Slots = [];

    /// <summary>
    ///     Sound to play when switching guns.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound = null;
}

/// <summary>
///     Raised after the component's fields are updated, on the parent entity (the one owning the selected entity).
///         The nullness of SelectedUid and SelectedSlotId is mutual.
/// </summary>
[ByRefEvent]
public record struct GunSwitchedEvent(Entity<GunSwitchingComponent> ParentUid, EntityUid? SelectedUid, string? SelectedSlotId);