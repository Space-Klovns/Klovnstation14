using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     A hatch where raid loot is sold for scrip: use an item on it. Shared so the client marks the interaction
///         handled too, and doesn't predict whatever the item would otherwise do. No state is networked.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsRaidSellPointComponent : Component
{
    [DataField]
    public SoundSpecifier? SellSound;

    [DataField]
    public SoundSpecifier? RefuseSound;
}
