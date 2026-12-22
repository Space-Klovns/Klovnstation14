using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Klovnmed.ItemLimb;

/// <summary>
///     On a body standing on an item limb (<see cref="KsItemLimbComponent"/>), which slows it. With a whole leg that is
///         a melee weapon it also has a sensor at its feet, and starting to touch a mob lying down hurts it with that
///         leg, once each time.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsSharedItemLimbSystem))]
public sealed partial class KsItemLimbBodyComponent : Component
{
    [DataField, AutoNetworkedField]
    public float SpeedModifier = 1f;

    /// <summary>
    ///     The leg that hurts whoever is lying underfoot, or null when none does.
    /// </summary>
    [DataField, AutoNetworkedField]
    public EntityUid? TrampleLeg;
}
