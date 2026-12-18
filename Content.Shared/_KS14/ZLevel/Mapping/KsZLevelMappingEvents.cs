using Robust.Shared.Serialization;

namespace Content.Shared._KS14.ZLevel.Mapping;

// What a mapper asks of the server about z-levels, from the mapping screen. Every one is checked on the server for
//      AdminFlags.Mapping and for naming a map that is a z-level; none of them is trusted for more than that.

/// <summary>
///     Moves the sender's attached entity onto <see cref="Map"/>, to the same position in the world.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsZLevelMappingJumpEvent(NetEntity map) : EntityEventArgs
{
    public readonly NetEntity Map = map;
}

/// <summary>
///     Makes a new z-level directly above or below <see cref="Map"/>, in its stack and with its environment, and moves
///         the sender onto it. It is paused and not map-initialised if <see cref="Map"/> is.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsZLevelMappingCreateLevelEvent(NetEntity map, bool above) : EntityEventArgs
{
    public readonly NetEntity Map = map;
    public readonly bool Above = above;
}

/// <summary>
///     Swaps <see cref="Map"/> with the z-level above it, or below it.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsZLevelMappingMoveLevelEvent(NetEntity map, bool up) : EntityEventArgs
{
    public readonly NetEntity Map = map;
    public readonly bool Up = up;
}

/// <summary>
///     Takes <see cref="Map"/> out of its stack, leaving it a z-level on its own.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsZLevelMappingDetachLevelEvent(NetEntity map) : EntityEventArgs
{
    public readonly NetEntity Map = map;
}

/// <summary>
///     Puts <see cref="Other"/>, a map on its own, above the top of <see cref="Map"/>'s stack or below its bottom.
///         <see cref="Other"/> becomes a z-level if it is not one already.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsZLevelMappingLinkLevelEvent(NetEntity map, NetEntity other, bool above) : EntityEventArgs
{
    public readonly NetEntity Map = map;
    public readonly NetEntity Other = other;
    public readonly bool Above = above;
}

/// <summary>
///     Deletes <see cref="Map"/>, which has to be in a stack with others. Whoever is mapping on it is moved to a
///         z-level next to it first.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsZLevelMappingDeleteLevelEvent(NetEntity map) : EntityEventArgs
{
    public readonly NetEntity Map = map;
}

/// <summary>
///     Sets how far <see cref="Map"/> sits below the z-level above it. The server clamps it to the shallowest allowed,
///         and refuses one that is not a finite number.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsZLevelMappingSetDepthEvent(NetEntity map, float depth) : EntityEventArgs
{
    public readonly NetEntity Map = map;
    public readonly float Depth = depth;
}
