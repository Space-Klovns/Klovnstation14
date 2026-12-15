using System.Numerics;
using Content.Shared._KS14.FarSound;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;

namespace Content.Server._KS14.Shuttles.FarSound;

/// <summary>
///     Optional on a shuttle grid: overrides the far sounds heard when it leaves or arrives by FTL.
///     Ranges are measured from the grid's edge, not from its origin.
/// </summary>
[RegisterComponent]
public sealed partial class KsFtlFarSoundComponent : Component
{
    /// <summary>
    ///     The default departure sound, played on shuttles without this component.
    /// </summary>
    public static readonly FarSoundData DefaultDeparture = new()
    {
        Sound = new SoundPathSpecifier("/Audio/_KS14/Effects/Shuttle/ftl_depart_distant.ogg"),
        Range = new Vector2(SharedAudioSystem.DefaultSoundRange, 250f),
    };

    /// <summary>
    ///     The default arrival sound, played on shuttles without this component.
    /// </summary>
    public static readonly FarSoundData DefaultArrival = new()
    {
        Sound = new SoundPathSpecifier("/Audio/_KS14/Effects/Shuttle/ftl_arrive_distant.ogg"),
        Range = new Vector2(SharedAudioSystem.DefaultSoundRange, 250f),
    };

    /// <summary>
    ///     The departure sound; default if not set, or null for no departure sound.
    /// </summary>
    [DataField]
    public FarSoundData? Departure = DefaultDeparture;

    /// <summary>
    ///     The arrival sound; default if not set, or null for no arrival sound.
    /// </summary>
    [DataField]
    public FarSoundData? Arrival = DefaultArrival;

    /// <summary>
    ///     A silent shuttle makes no far sound at all.
    /// </summary>
    [DataField]
    public bool Silent;
}
