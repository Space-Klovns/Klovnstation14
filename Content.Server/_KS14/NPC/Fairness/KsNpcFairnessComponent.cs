namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     What makes a raid NPC fight like someone a player can beat: one settings block per behaviour, each read by its
///         own system. An NPC without it fights as it always has, so only the raid's NPCs are given it (their
///         prototypes, and the Redacted through <c>KsRaidResponse.arrivalComponents</c>); turrets never.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
[Access(typeof(KsNpcDrawSystem))]
public sealed partial class KsNpcFairnessComponent : Component
{
    /// <summary>
    ///     A beat to shout and raise the weapon before the first shot. See <see cref="KsNpcDrawSystem"/>.
    /// </summary>
    [DataField, AlwaysPushInheritance]
    public KsNpcDrawSettings Draw = new();

    // Runtime state below: not saved, not settable from VV.

    /// <summary>
    ///     The target it last drew on.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? DrawTarget;

    /// <summary>
    ///     When it may first fire at <see cref="DrawTarget"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan DrawReadyAt;

    /// <summary>
    ///     When it last had <see cref="DrawTarget"/> in sight.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoPausedField]
    public TimeSpan LastSeenAt;
}
