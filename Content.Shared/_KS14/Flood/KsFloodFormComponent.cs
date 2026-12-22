using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._KS14.Flood;

public enum FloodForm
{
    Combat, Infector, Carrier, Constructor, Overseer, Juggernaut,
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class KsFloodFormComponent : Component
{
    [DataField(required: true)]
    public FloodForm Form;

    [DataField, AutoNetworkedField]
    public EntityUid? View;

    [DataField]
    public EntProtoId? Weapon;

    [DataField]
    public bool Reanimated;

    [DataField]
    public int Members = 1;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextMerge;

    [DataField, AutoNetworkedField]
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
    public TimeSpan NextCombatCheck;

    // Server-side AI bookkeeping, not predicted or sent to clients.
    [ViewVariables]
    public EntityUid? LastThrownGrenade;

    [DataField]
    public bool ProductionStarted;
}

// Only added to hosts that had no strap of their own.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsFloodHostComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Infector;

    [DataField]
    public EntityUid? ResistAction;
}
