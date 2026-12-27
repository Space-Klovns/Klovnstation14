using Content.Server.NPC.Pathfinding;

namespace Content.Server._KS14.NPC.Pathfinding;

/// <summary>
///     How much further than planned an NPC may walk to get where it is going, for a move that is only worth it if the walk
///         stays short. See NPCSteeringSystem.KsSetPlannedPath.
/// </summary>
/// <param name="Path">The way it is going, kept whole: what is left of it is what another way is held against.</param>
/// <param name="ExtraWalk">Tiles any other way may be longer than what is left of <paramref name="Path"/>.</param>
public readonly record struct KsWalkLimit(List<PathPoly> Path, float ExtraWalk);
