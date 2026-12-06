using Content.Shared._KS14.Light;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Purge;

/// <summary>
///     How a raid leads up to its purge: stages that begin as the time left reaches each mark, and the pulse at zero.
///         Shared, so the client reads the stages from data, with only the end time sent (<see cref="KsRaidPurgeClockComponent"/>).
/// </summary>
[Prototype]
public sealed partial class KsRaidPurgeSequencePrototype : IPrototype, ISerializationHooks
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>
    ///     In any order in YAML; longest first once loaded.
    /// </summary>
    [DataField(required: true)]
    public List<KsRaidPurgeStage> Stages = new();

    [DataField(required: true)]
    public KsRaidPurgePulse Pulse = default!;

    /// <summary>
    ///     How long the screen static takes to move to a new strength, as a stage begins or the lead-up ends, and to
    ///         come in as the front passes the player.
    /// </summary>
    [DataField]
    public TimeSpan StaticFadeTime = TimeSpan.FromSeconds(1);

    /// <summary>
    ///     How far the static's alpha vibrates, as a fraction of itself: 0.25 is within 75% to 125% of its strength.
    /// </summary>
    [DataField]
    public float StaticJitter = 0.25f;

    void ISerializationHooks.AfterDeserialization()
    {
        Stages.Sort((first, second) => second.Remaining.CompareTo(first.Remaining));
    }

    /// <summary>
    ///     The index into <see cref="Stages"/> of the stage that holds with <paramref name="remaining"/> left: the last
    ///         whose mark it has reached. -1 before the first.
    /// </summary>
    public int GetStage(TimeSpan remaining)
    {
        var stage = -1;
        for (var index = 0; index < Stages.Count && remaining <= Stages[index].Remaining; index++)
        {
            stage = index;
        }

        return stage;
    }
}

[DataDefinition]
public sealed partial class KsRaidPurgeStage
{
    /// <summary>
    ///     The stage begins as the time left reaches this.
    /// </summary>
    [DataField(required: true)]
    public TimeSpan Remaining;

    /// <summary>
    ///     Said on the raid map as the stage begins, with <c>$minutes</c> and <c>$seconds</c>: <see cref="Remaining"/>
    ///         in whole minutes, and in whole seconds (each the whole of it, not the rest after the other). Null: the
    ///         stage passes unannounced.
    /// </summary>
    [DataField]
    public LocId? Announcement;

    /// <summary>
    ///     Null: the announcer's own.
    /// </summary>
    [DataField]
    public SoundSpecifier? AnnouncementSound;

    /// <summary>
    ///     How the facility's bus lights look through this stage. Null: as they are.
    /// </summary>
    [DataField]
    public KsRaidPurgeStageLights? Lights;

    /// <summary>
    ///     Played on a loop to everyone on the raid map through the stage. Null: silence.
    /// </summary>
    [DataField]
    public SoundSpecifier? Klaxon;

    /// <summary>
    ///     How strongly the edges of the screen pulse red, 0 to 1.
    /// </summary>
    [DataField]
    public float BorderIntensity;

    /// <summary>
    ///     How strongly static covers the screen, 0 to 1.
    /// </summary>
    [DataField]
    public float StaticIntensity;

    /// <summary>
    ///     How often the camera jolts. Null: never.
    /// </summary>
    [DataField]
    public TimeSpan? ShakeInterval;

    /// <summary>
    ///     How far each jolt kicks the camera.
    /// </summary>
    [DataField]
    public float ShakeStrength;
}

/// <summary>
///     The look a purge stage gives every bus light of the raid map. A light that is out (broken, unpowered) stays out:
///         only its colour and brightness change.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPurgeStageLights
{
    /// <summary>
    ///     Null: the light's own.
    /// </summary>
    [DataField]
    public Color? Color;

    /// <summary>
    ///     The light's own energy is multiplied by this while <see cref="Color"/> holds it.
    /// </summary>
    [DataField]
    public float EnergyFactor = 1f;

    /// <summary>
    ///     Null: steady.
    /// </summary>
    [DataField]
    public KsLightPulse? Pulse;
}

/// <summary>
///     The purge itself, at zero.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPurgePulse
{
    /// <summary>
    ///     How fast the front spreads from the clock's origin, in metres (tiles) a second. Nothing is purged before the
    ///         front reaches it.
    /// </summary>
    [DataField(required: true)]
    public float Speed;

    /// <summary>
    ///     The front, as drawn: its colour (alpha is how strongly it tints), how wide a band it is and how far it bends
    ///         what is behind it, in metres.
    /// </summary>
    [DataField(required: true)]
    public Color WaveColor;

    [DataField(required: true)]
    public float WaveWidth;

    [DataField(required: true)]
    public float WaveDistortion;

    /// <summary>
    ///     As the front passes a player: their screen washed in this colour, fading over <see cref="FlashTime"/>, a
    ///         camera kick and this sound. From then on static covers their screen this strongly.
    /// </summary>
    [DataField(required: true)]
    public Color FlashColor;

    [DataField(required: true)]
    public TimeSpan FlashTime;

    [DataField(required: true)]
    public float PassKick;

    [DataField]
    public SoundSpecifier? PassSound;

    [DataField(required: true)]
    public float PassStaticIntensity;

    [DataField]
    public LocId? Announcement;

    /// <summary>
    ///     Null: the announcer's own.
    /// </summary>
    [DataField]
    public SoundSpecifier? AnnouncementSound;
}
