using Robust.Shared.Audio;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     Makes an extraction point a cargo lift: it takes no one while it has no power. The lift is a power load of its raid
///         map's bus (<c>KsPowerBusLoad</c>), so on a map with the district grid it follows its own district's strip
///         and the district's strip-less neighbours follow the core, with no lookup of ours. Only settings: the machine's
///         lines and sounds, which the client reads from the prototype as the server does.
/// </summary>
[RegisterComponent]
public sealed partial class KsExtractionLiftComponent : Component
{
    /// <summary>
    ///     What the lift says to someone who uses it unpowered, and what a use refused for it shows on examine.
    /// </summary>
    [DataField]
    public LocId NoPowerMessage = "ks-extraction-lift-no-power";

    [DataField]
    public SoundSpecifier? NoPowerSound;

    /// <summary>
    ///     What the lift says, and plays, to everyone near when its power returns.
    /// </summary>
    [DataField]
    public LocId PowerRestoredMessage = "ks-extraction-lift-power-restored";

    [DataField]
    public SoundSpecifier? PowerRestoredSound;

    /// <summary>
    ///     What the lift says, and plays, to everyone near when its power goes.
    /// </summary>
    [DataField]
    public LocId PowerLostMessage = "ks-extraction-lift-power-lost";

    [DataField]
    public SoundSpecifier? PowerLostSound;
}
