namespace Content.Server.NPC.Systems;

/// <summary>
///     What steering does about the doors in its way besides opening them. See the Doors part of the npc-htn skill.
/// </summary>
public sealed partial class NPCSteeringSystem
{
    /// <summary>
    ///     Whether any of what is in the way is a door. Open doors collide with nothing, so are not among it, though the
    ///         poly's flags say Door until its chunk is rebuilt.
    /// </summary>
    private bool KsHasDoor(List<EntityUid> obstacleUids)
    {
        foreach (var obstacleUid in obstacleUids)
        {
            if (_doorQuery.HasComponent(obstacleUid))
                return true;
        }

        return false;
    }
}
