namespace Content.Server._KS14.Extraction.Devices;

/// <summary>
///     On a chronometer while a mob holds it in a hand or wears it in a slot: who, kept by
///         <see cref="KsRaidWatchSystem"/> as the watch moves in and out of containers. Only these watches are ticked.
///         Not saved: worked out again at map init.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsRaidWatchSystem))]
public sealed partial class KsRaidWatchHeldComponent : Component
{
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid HolderUid;
}
