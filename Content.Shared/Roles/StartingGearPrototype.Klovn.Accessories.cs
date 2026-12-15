using Content.Shared._KS14.Accessories;
using Robust.Shared.Prototypes;

namespace Content.Shared.Roles;

public sealed partial class StartingGearPrototype : IKsAccessoryLoadout
{
    /// <inheritdoc/>
    [DataField]
    [AlwaysPushInheritance]
    public List<EntProtoId> KsAccessories { get; private set; } = new();
}
