using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// A form that, when autonomous, uses its actions that produce more forms.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodAbilityUseSystem))]
public sealed partial class KsFloodAbilityUserComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextUse;

    [DataField]
    public TimeSpan UseInterval = TimeSpan.FromSeconds(5);

    /// <summary>Whether it has had one production cycle, before which it makes no infectors.</summary>
    [DataField]
    public bool ProductionStarted;

    /// <summary>No constructor is made while <see cref="NearbyBuilderLimit"/> are this close.</summary>
    [DataField]
    public float BuilderRange = 5f;

    [DataField]
    public int NearbyBuilderLimit = 2;
}
