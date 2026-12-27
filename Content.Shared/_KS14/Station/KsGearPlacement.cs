using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Station;

/// <summary>
///     Filled in while starting gear is equipped, for a caller that needs to know what became of it.
/// </summary>
public sealed class KsGearPlacement
{
    /// <summary>
    ///     What ended up in an inventory slot.
    /// </summary>
    public readonly List<EntityUid> Equipped = new();

    /// <summary>
    ///     What nothing could hold: no such bag, no room, no empty hand, or a slot already taken. It lies at the mob's feet.
    /// </summary>
    public readonly List<EntityUid> Unplaced = new();

    /// <summary>
    ///     Accessories with no jumpsuit to go on, or none that takes them. They are in the mob's hands, or at its feet if
    ///         those are full.
    /// </summary>
    public readonly List<EntityUid> Unattached = new();

    /// <summary>
    ///     What was never spawned, as the mob has no such slot, or no hands.
    /// </summary>
    public readonly List<EntProtoId> Missing = new();
}
