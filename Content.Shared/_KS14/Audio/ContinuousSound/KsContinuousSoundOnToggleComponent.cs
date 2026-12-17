using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Audio.ContinuousSound;

/// <summary>
///     Plays a continuous sound while this item is toggled on (<see cref="Content.Shared.Item.ItemToggle.Components.ItemToggleComponent"/>).
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(KsContinuousSoundTriggerSystem))]
public sealed partial class KsContinuousSoundOnToggleComponent : Component
{
    [DataField(required: true)]
    public ProtoId<KsContinuousSoundPrototype> Sound;
}
