using Robust.Shared.GameStates;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     On someone who sees through night vision worn by them (<see cref="WearablePhosphorNightVisionComponent"/>).
///         The night vision image is drawn only for a viewer with this.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState(raiseAfterAutoHandleState: true), AutoGenerateComponentPause]
[Access(typeof(WearablePhosphorNightVisionSystem), typeof(PhosphorNightVisionRecipientSystem))]
public sealed partial class PhosphorNightVisionRecipientComponent : Component
{
    /// <summary>
    ///     When the viewer was last flashed, if ever. The image is blown out for a while after it.
    /// </summary>
    [DataField, AutoNetworkedField, AutoPausedField]
    public TimeSpan? LastFlashTime;

    /// <summary>
    ///     How long the last flash lasted.
    /// </summary>
    [DataField, AutoNetworkedField]
    public TimeSpan LastFlashDuration;

    /// <summary>
    ///     The worn night vision sources that gave this.
    /// </summary>
    [DataField, AutoNetworkedField]
    public HashSet<EntityUid> SourceUids = [];
}
