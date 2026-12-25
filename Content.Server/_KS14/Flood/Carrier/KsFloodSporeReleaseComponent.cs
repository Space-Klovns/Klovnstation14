using Content.Shared._KS14.Flood;
using Content.Shared.Chemistry.Components;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Carrier;

/// <summary>
/// The cloud of spores that a Flood form lets out when it bursts.
/// </summary>
[RegisterComponent]
[Access(typeof(KsFloodReleaseSystem))]
public sealed partial class KsFloodSporeReleaseComponent : Component
{
    /// <summary>
    /// What the cloud is made of.
    /// </summary>
    [DataField(required: true)]
    public Solution Solution = default!;

    /// <summary>
    /// The smoke entity that carries the solution.
    /// </summary>
    [DataField]
    public EntProtoId CloudPrototype = "Smoke";

    /// <summary>
    /// How long the cloud lasts.
    /// </summary>
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How many more tiles the cloud spreads to.
    /// </summary>
    [DataField]
    public int SpreadAmount;

    /// <summary>
    /// Played as the form bursts.
    /// </summary>
    [DataField]
    public SoundSpecifier Sound = KsFloodSounds.Path("/Audio/_KS14/Flood/burst.ogg");
}
