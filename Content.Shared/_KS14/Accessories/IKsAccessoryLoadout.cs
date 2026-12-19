using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Accessories;

/// <summary>
///     Starting gear that also hands out accessories, which are attached to the jumpsuit once there is one.
/// </summary>
public interface IKsAccessoryLoadout
{
    /// <summary>
    ///     Accessories to spawn and attach to the jumpsuit.
    /// </summary>
    List<EntProtoId> KsAccessories { get; }
}
