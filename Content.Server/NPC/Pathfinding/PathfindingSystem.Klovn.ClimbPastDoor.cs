using Content.Shared.NPC;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    /// <summary>
    ///     What getting over what is left on a poly costs once its doors are open, on top of the doors: a counter under a
    ///         firelock, with a windoor each side. 0 if there is no way over it for <paramref name="flags"/>, however many of
    ///         the doors open.
    /// </summary>
    private static float GetClimbPastDoorCost(PathFlags flags, PathfindingData data)
    {
        if ((flags & PathFlags.Climbing) != 0x0 && CanClimbOnto(flags, data.Flags))
            return ClimbCost;

        // Smashed out of the way, the same as anywhere else.
        return (flags & PathFlags.Smashing) != 0x0 && data.Damage > 0f
            ? 10f + data.Damage / 10f
            : 0f;
    }
}
