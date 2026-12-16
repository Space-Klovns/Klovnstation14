using Content.Shared.NPC.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.TeslaGate;

/// <summary>
///     Makes a <see cref="TeslaGateComponent"/> stand down while a living mob of a garrison faction is nearby,
///         so the garrison can walk through its own gates. There is no immunity: a garrison mob touching a live gate is shocked.
///     Server-authoritative; clients see the phase through appearance data and hear the sounds.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class TeslaGateGarrisonComponent : Component
{
    /// <summary>
    ///     Living members of any of these factions put the gate into standby.
    /// </summary>
    [DataField]
    public HashSet<ProtoId<NpcFactionPrototype>> Factions = [];

    /// <summary>
    ///     How far from the gate a garrison mob is noticed. Should exceed the distance a mob covers between checks.
    /// </summary>
    [DataField]
    public float DetectionRadius = 6f;

    /// <summary>
    ///     How long the gate stays in standby after the last garrison mob left.
    /// </summary>
    [DataField]
    public TimeSpan HoldTime = TimeSpan.FromSeconds(4);

    /// <summary>
    ///     How long the gate shows it is arming before it goes live.
    /// </summary>
    [DataField]
    public TimeSpan TelegraphTime = TimeSpan.FromSeconds(2);

    /// <summary>
    ///     Time between range lookups.
    /// </summary>
    [DataField]
    public TimeSpan CheckInterval = TimeSpan.FromSeconds(0.25);

    [DataField]
    public SoundSpecifier? StandbySound;

    [DataField]
    public SoundSpecifier? TelegraphSound;

    [ViewVariables]
    public TeslaGateGarrisonPhase Phase = TeslaGateGarrisonPhase.Live;

    /// <summary>
    ///     Whether the last check found a garrison mob in range.
    /// </summary>
    [ViewVariables]
    public bool GarrisonPresent;

    /// <summary>
    ///     When the current <see cref="TeslaGateGarrisonPhase.Hold"/> or <see cref="TeslaGateGarrisonPhase.Telegraph"/> ends.
    /// </summary>
    [ViewVariables, AutoPausedField]
    public TimeSpan PhaseEndTime = TimeSpan.Zero;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextCheckTime = TimeSpan.Zero;
}

[Serializable, NetSerializable]
public enum TeslaGateGarrisonPhase : byte
{
    /// <summary>Normal operation.</summary>
    Live,

    /// <summary>A garrison mob is nearby; the gate does not shock.</summary>
    Standby,

    /// <summary>The garrison left; the gate still does not shock.</summary>
    Hold,

    /// <summary>About to go live; the gate does not shock yet.</summary>
    Telegraph,
}

[Serializable, NetSerializable]
public enum TeslaGateGarrisonVisuals : byte { State }

[Serializable, NetSerializable]
public enum TeslaGateGarrisonVisualState : byte
{
    Live,
    Standby,
    Telegraph,
}
