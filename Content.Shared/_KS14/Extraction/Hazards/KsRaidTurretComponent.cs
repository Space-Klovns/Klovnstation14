using Content.Shared.NPC.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Hazards;

/// <summary>
///     A turret that answers to a <see cref="KsRaidTurretConsoleComponent"/>: its mode sets whom it shoots, whether
///         it works at all, and the colour of its lamp and laser sight.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(SharedKsRaidTurretSystem))]
public sealed partial class KsRaidTurretComponent : Component
{
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsRaidTurretMode Mode = KsRaidTurretMode.Armed;

    /// <summary>
    ///     The factions it belongs to while armed.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> ArmedFactions = new();

    /// <summary>
    ///     The factions it belongs to once rogue: one that every other side is hostile to, and it to them.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> RogueFactions = new();

    /// <summary>
    ///     The colour of its lamp and laser sight while armed.
    /// </summary>
    [DataField]
    public Color ArmedColor = Color.Orange;

    /// <summary>
    ///     The colour of its lamp and laser sight once rogue.
    /// </summary>
    [DataField]
    public Color RogueColor = Color.Red;

    /// <summary>
    ///     The console it answers to; null once that is gone, and until it is linked. Kept in step with the console's
    ///         <see cref="KsRaidTurretConsoleComponent.Turrets"/> by <see cref="SharedKsRaidTurretSystem"/>, so read-only
    ///         in VV.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public EntityUid? Console;
}
