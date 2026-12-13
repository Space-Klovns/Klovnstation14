using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Physics;
using Content.Shared.Tag;
using Robust.Shared.Map.Enumerators;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

/// <summary>
///     What stands on a tile, as far as a walking mob is concerned. Only hard, colliding anchored entities count.
/// </summary>
[Flags]
public enum KsTileWalkFlags : byte
{
    None = 0,

    /// <summary>
    ///     Nothing anchored on it that a standing mob would collide with, doors and climbables included.
    /// </summary>
    Free = 1 << 0,

    Door = 1 << 1,

    /// <summary>
    ///     Something anchored on it that stops a mob, other than a door: a wall, a machine, a table.
    /// </summary>
    Blocked = 1 << 2,

    /// <summary>
    ///     A real wall or window is on it, ahead of any door: the only thing a wall fixture is hung on. Only set when the
    ///         caller hands <see cref="KsTileWalkability.Classify"/> the wall tags.
    /// </summary>
    Wall = 1 << 3,

    /// <summary>
    ///     Set with <see cref="Blocked"/> when everything that stops the mob can be climbed over (a table, a railing).
    /// </summary>
    Climbable = 1 << 4,
}

/// <summary>
///     The queries <see cref="KsTileWalkability.Classify"/> reads a tile's anchored entities with.
/// </summary>
public readonly record struct KsTileWalkabilityQueries(
    EntityQuery<PhysicsComponent> Physics,
    EntityQuery<DoorComponent> Doors,
    EntityQuery<ClimbableComponent> Climbables);

/// <summary>
///     The one rule for whether a mob can stand on, or get across, a tile: read by the dungeon's corridor network, the
///         raid layout and the raid's tile system alike.
/// </summary>
public static class KsTileWalkability
{
    private const int MobMask = (int) CollisionGroup.MobMask;
    private const int MobLayer = (int) CollisionGroup.MobLayer;

    /// <summary>
    ///     Classifies one tile from its anchored entities.
    /// </summary>
    /// <param name="tagSystem">With <paramref name="wallTags"/>, sets <see cref="KsTileWalkFlags.Wall"/>; else never.</param>
    /// <param name="wallTags">The tags that make a structure a real wall or window.</param>
    public static KsTileWalkFlags Classify(
        AnchoredEntitiesEnumerator anchored,
        in KsTileWalkabilityQueries queries,
        TagSystem? tagSystem = null,
        ProtoId<TagPrototype>[]? wallTags = null)
    {
        var flags = KsTileWalkFlags.Free;
        var unclimbable = false;
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (!queries.Physics.TryComp(anchoredUid, out var physicsComponent) || !physicsComponent.CanCollide || !physicsComponent.Hard)
                continue;

            // Not only the Impassable layer: airlocks, machines and some walls block mobs through the Mid and High
            // layers alone.
            var stopsMobs = (physicsComponent.CollisionLayer & MobMask) != 0;
            if (stopsMobs || (physicsComponent.CollisionMask & MobLayer) != 0)
                flags &= ~KsTileWalkFlags.Free;

            if (queries.Doors.HasComp(anchoredUid))
                flags |= KsTileWalkFlags.Door;
            else if (stopsMobs)
            {
                flags |= KsTileWalkFlags.Blocked;
                unclimbable |= !queries.Climbables.HasComp(anchoredUid);
            }

            // Only counted until a door turns up on the tile, so a door in a wall line reads as a door. A wall anchored
            // before the door still counts: the raid's layouts were recorded with that order, and reading it otherwise
            // would move them.
            if (tagSystem != null && wallTags != null && (flags & KsTileWalkFlags.Door) == 0 && tagSystem.HasAnyTag(anchoredUid.Value, wallTags))
                flags |= KsTileWalkFlags.Wall;
        }

        if ((flags & KsTileWalkFlags.Blocked) != 0 && !unclimbable)
            flags |= KsTileWalkFlags.Climbable;

        return flags;
    }

    /// <summary>
    ///     Whether a mob can get across the tile: nothing stops it but doors (they open) and climbables (vaulted).
    /// </summary>
    public static bool IsPassable(KsTileWalkFlags flags)
    {
        return (flags & KsTileWalkFlags.Blocked) == 0 || (flags & KsTileWalkFlags.Climbable) != 0;
    }
}
