using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Damage.SelfHealing;

/// <summary>
///     On something with a <see cref="Content.Shared._KS14.Damage.SelfHealing.KsSelfHealingComponent"/> for as long as it has damage to heal, so
///         that everything unhurt costs nothing.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsSelfHealingSystem))]
public sealed partial class KsActiveSelfHealingComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextHeal;
}
