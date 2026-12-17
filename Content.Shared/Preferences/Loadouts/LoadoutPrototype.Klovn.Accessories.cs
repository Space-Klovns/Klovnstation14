using Content.Shared._KS14.Accessories;
using Robust.Shared.Prototypes;

namespace Content.Shared.Preferences.Loadouts;

public sealed partial class LoadoutPrototype : IKsAccessoryLoadout
{
    /// <inheritdoc/>
    [DataField]
    public List<EntProtoId> KsAccessories { get; private set; } = new();
}
