using Content.Shared.Chat.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     How long an NPC takes to shout and raise its weapon before its first shot at a target it has just seen
///         (<see cref="KsNpcDrawSystem"/>): <see cref="Time"/>, times each factor that applies, capped at
///         <see cref="MaxFactor"/>.
/// </summary>
[DataDefinition]
public sealed partial class KsNpcDrawSettings
{
    /// <summary>
    ///     The beat before the first shot at a target it saw coming, facing it, in the light.
    /// </summary>
    [DataField]
    public TimeSpan Time = TimeSpan.FromSeconds(0.6);

    /// <summary>
    ///     Applied when it was not already fighting: no <see cref="AlertMarker"/>, and no target in the last
    ///         <see cref="SurpriseWindow"/>.
    /// </summary>
    [DataField]
    public float SurpriseFactor = 1.5f;

    /// <summary>
    ///     Applied when the target was further than <see cref="BehindAngle"/> from where it faced when it saw it.
    /// </summary>
    [DataField]
    public float BehindFactor = 1.4f;

    /// <summary>
    ///     Applied when the target looks darker to it than its perception's <c>darkAimLightLevel</c>. Never for an NPC
    ///         without perception.
    /// </summary>
    [DataField]
    public float DarkFactor = 1.3f;

    /// <summary>
    ///     The cap on the product of the factors.
    /// </summary>
    [DataField]
    public float MaxFactor = 2.2f;

    /// <summary>
    ///     Out of sight this long, a target seen again is drawn on in full again.
    /// </summary>
    [DataField]
    public TimeSpan ForgetTime = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     The beat, as a fraction of <see cref="Time"/>, for a switch to a new target while it was firing at another one
    ///         within <see cref="ForgetTime"/>; no other factor applies.
    /// </summary>
    [DataField]
    public float RetargetFactor = 0.4f;

    /// <summary>
    ///     How far off its facing, either way, a target is behind it.
    /// </summary>
    [DataField]
    public Angle BehindAngle = Angle.FromDegrees(100);

    /// <summary>
    ///     An NPC that had a target this recently is not surprised by the next.
    /// </summary>
    [DataField]
    public TimeSpan SurpriseWindow = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The HTN virtual marker that says it is already fighting (the operatives' <c>OpInCombat</c>); null for an NPC
    ///         whose HTN sets none, which goes by <see cref="SurpriseWindow"/> alone.
    /// </summary>
    [DataField]
    public string? AlertMarker;

    /// <summary>
    ///     How often at most it shouts as it draws: the voice set's <c>Contact</c> callout is held back this long.
    /// </summary>
    [DataField]
    public TimeSpan ShoutCooldown = TimeSpan.FromSeconds(5);

    /// <summary>
    ///     The HTN blackboard key its own contact voiceline keeps its cooldown under (<c>SpeakOperator.cooldownID</c>):
    ///         while it is live the NPC has just said that line, so the draw says nothing; when the draw speaks it sets it,
    ///         so the line is not said straight after. Null for an NPC whose HTN says no such line.
    /// </summary>
    [DataField]
    public string? SharedLineCooldownKey;

    /// <summary>
    ///     An emote it makes as it draws, for its sound; null for none.
    /// </summary>
    [DataField]
    public ProtoId<EmotePrototype>? Emote;

    /// <summary>
    ///     The sound of the weapon coming up, played as it draws; null for none.
    /// </summary>
    [DataField]
    public SoundSpecifier? Sound;
}
