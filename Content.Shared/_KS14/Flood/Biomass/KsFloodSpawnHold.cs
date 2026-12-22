using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Why a growth is not working on its next carrier.
/// </summary>
[Serializable, NetSerializable]
public enum KsFloodSpawnHold : byte
{
    /// <summary>
    /// Nothing holds it.
    /// </summary>
    None,

    /// <summary>
    /// Too many of its own carriers are still alive.
    /// </summary>
    Offspring,

    /// <summary>
    /// The hive is at its population cap.
    /// </summary>
    Population,

    /// <summary>
    /// Too many forms are standing around it.
    /// </summary>
    Crowded,
}
