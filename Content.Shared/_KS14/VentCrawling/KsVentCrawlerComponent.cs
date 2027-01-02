using Content.Shared.Physics;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.VentCrawling;

/// <summary>
/// Something that can climb into a <see cref="KsVentOpeningComponent"/> and travel through the pipes behind it.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsVentCrawlerComponent : Component
{
    /// <summary>
    /// How close it must be to an opening to climb in.
    /// </summary>
    [DataField]
    public float EnterRange = 1.5f;

    [DataField]
    public TimeSpan EnterTime = TimeSpan.FromSeconds(1);

    [DataField]
    public TimeSpan LeaveTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How fast it moves along the pipes, in tiles per second.
    /// </summary>
    [DataField]
    public float Speed = 8f;

    /// <summary>
    /// What must not be on the tile it comes out on.
    /// </summary>
    [DataField]
    public CollisionGroup ExitMask = CollisionGroup.SmallMobMask;

    /// <summary>
    /// Heard from the floor above while it moves.
    /// </summary>
    [DataField]
    public SoundSpecifier? ScuttleSound = new SoundCollectionSpecifier("KsVentScuttle",
        AudioParams.Default.WithVolume(-10f).WithMaxDistance(6f).WithVariation(0.15f));

    [DataField]
    public TimeSpan ScuttleInterval = TimeSpan.FromSeconds(0.4);

    /// <summary>
    /// Heard at an opening when it starts to climb out.
    /// </summary>
    [DataField]
    public SoundSpecifier? LeaveSound = new SoundCollectionSpecifier("KsVentScuttle",
        AudioParams.Default.WithVolume(-2f).WithMaxDistance(10f).WithVariation(0.15f));
}
