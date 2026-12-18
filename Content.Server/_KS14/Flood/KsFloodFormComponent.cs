using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Flood;

public enum FloodForm
{
    Combat, Infector, Carrier, Constructor, Overseer, Juggernaut,
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class KsFloodFormComponent : Component
{
    [DataField(required: true)]
    public FloodForm Form;

    [DataField]
    public EntProtoId? Weapon;

    [DataField]
    public bool Reanimated;

    [DataField]
    public int Members = 1;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextMerge;

    [DataField]
    public bool Silenced;

    [DataField]
    public EntityUid? Host;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextBite;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? ConvertAt;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextBuild;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpawn;
}

// Only added to hosts that had no strap of their own.
[RegisterComponent]
public sealed partial class KsFloodHostComponent : Component
{
    [DataField]
    public EntityUid Infector;

    [DataField]
    public EntityUid? ResistAction;
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class KsBiomassComponent : Component
{
    [DataField]
    public bool Floor;

    [DataField]
    public bool Growth;

    [DataField]
    public bool Spores;

    [DataField]
    public bool Warned;

    [DataField]
    public List<EntityUid> Offspring = new();

    [DataField]
    public EntityUid? Seed;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpawn;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextGas;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSpread;
}

[RegisterComponent]
public sealed partial class KsFloodOutbreakComponent : Component;
