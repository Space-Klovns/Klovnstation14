using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood.Npc.Abilities;

/// <summary>
/// A form that, when autonomous, uses its actions that produce more forms.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsFloodAbilityUseSystem))]
public sealed partial class KsFloodAbilityUserComponent : Component
{
    /// <summary>
    /// When the NPC may next use an ability.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextUse;

    /// <summary>
    /// How long the NPC waits between abilities.
    /// </summary>
    [DataField]
    public TimeSpan UseInterval = TimeSpan.FromSeconds(5);

    /// <summary>Whether it has had one production cycle, before which it makes no infectors.</summary>
    [DataField]
    public bool ProductionStarted;

    /// <summary>No constructor is made while <see cref="NearbyBuilderLimit"/> are this close.</summary>
    [DataField]
    public float BuilderRange = 5f;

    /// <summary>
    /// With this many constructors nearby, the NPC spawns no more.
    /// </summary>
    [DataField]
    public int NearbyBuilderLimit = 2;

    /// <summary>
    /// No infector is made while <see cref="NearbyInfectorLimit"/> are this close.
    /// </summary>
    [DataField]
    public float InfectorRange = 7f;

    /// <summary>
    /// With this many infectors nearby, every member of a swarm counted, the NPC spawns no more.
    /// </summary>
    [DataField]
    public int NearbyInfectorLimit = 6;
}
