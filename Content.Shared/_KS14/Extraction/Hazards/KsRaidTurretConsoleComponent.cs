using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Hazards;

/// <summary>
///     The console that sets the mode of the <see cref="KsRaidTurretComponent"/>s linked to it. Using it toggles them
///         between armed and off after a short do-after; an alternative verb sends them rogue, for good. It does
///         nothing without power, and the turrets keep their mode when it goes dark.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, Access(typeof(SharedKsRaidTurretSystem))]
public sealed partial class KsRaidTurretConsoleComponent : Component
{
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsRaidTurretMode Mode = KsRaidTurretMode.Armed;

    /// <summary>
    ///     The turrets linked to it, kept in step with their <see cref="KsRaidTurretComponent.Console"/> by
    ///         <see cref="SharedKsRaidTurretSystem.Link"/> and <see cref="SharedKsRaidTurretSystem.Unlink"/>: read-only
    ///         in VV, as a write there would leave the two ends disagreeing.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<EntityUid> Turrets = new();

    /// <summary>
    ///     How long switching between armed and off takes.
    /// </summary>
    [DataField]
    public TimeSpan ToggleDelay = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     How long sending the turrets rogue takes.
    /// </summary>
    [DataField]
    public TimeSpan RogueDelay = TimeSpan.FromSeconds(10);

    /// <summary>
    ///     Whether rogue can be undone. It cannot.
    /// </summary>
    [DataField]
    public bool RogueIsFinal = true;

    /// <summary>
    ///     How far NPCs hear the override begin.
    /// </summary>
    [DataField]
    public float RogueDisturbanceRange = 12f;

    [DataField]
    public SoundSpecifier? ArmedSound = new SoundPathSpecifier("/Audio/Machines/high_tech_confirm.ogg");

    [DataField]
    public SoundSpecifier? OffSound = new SoundPathSpecifier("/Audio/Machines/buzz-sigh.ogg");

    [DataField]
    public SoundSpecifier? RogueSound = new SoundPathSpecifier("/Audio/Machines/alarm.ogg");

    [DataField]
    public SoundSpecifier? DeniedSound = new SoundPathSpecifier("/Audio/Machines/custom_deny.ogg");

    [DataField]
    public LocId ArmedLine = "ks-raid-turret-console-armed";

    [DataField]
    public LocId OffLine = "ks-raid-turret-console-off";

    [DataField]
    public LocId RogueBeginLine = "ks-raid-turret-console-rogue-begin";

    [DataField]
    public LocId RogueLine = "ks-raid-turret-console-rogue";

    /// <summary>
    ///     What it says to anyone using it after the turrets went rogue.
    /// </summary>
    [DataField]
    public LocId FinalLine = "ks-raid-turret-console-final";

    /// <summary>
    ///     What the user is told as the do-after to set the turrets armed, off or rogue begins.
    /// </summary>
    [DataField]
    public LocId StartArmedLine = "ks-raid-turret-console-start-armed";

    [DataField]
    public LocId StartOffLine = "ks-raid-turret-console-start-off";

    [DataField]
    public LocId StartRogueLine = "ks-raid-turret-console-start-rogue";

    [DataField]
    public LocId ExamineArmed = "ks-raid-turret-console-examine-armed";

    [DataField]
    public LocId ExamineOff = "ks-raid-turret-console-examine-off";

    [DataField]
    public LocId ExamineRogue = "ks-raid-turret-console-examine-rogue";

    [DataField]
    public LocId RogueVerb = "ks-raid-turret-console-verb-rogue";
}

/// <summary>
///     Using the console until it sets its turrets to <see cref="TargetMode"/>.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidTurretConsoleDoAfterEvent : DoAfterEvent
{
    [DataField]
    public KsRaidTurretMode TargetMode;

    public KsRaidTurretConsoleDoAfterEvent()
    {
    }

    public KsRaidTurretConsoleDoAfterEvent(KsRaidTurretMode targetMode)
    {
        TargetMode = targetMode;
    }

    public override DoAfterEvent Clone() => this;
}
