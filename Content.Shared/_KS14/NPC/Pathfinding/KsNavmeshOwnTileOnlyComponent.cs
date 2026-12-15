namespace Content.Shared._KS14.NPC.Pathfinding;

/// <summary>
///     Keeps something to the navmesh tile its centre is on, however far its hard fixtures reach. Without it a body
///         whose fixtures reach well past its own tile (a wreck, a big machine) blocks every tile it covers, see
///         <c>PathfindingSystem.KsReachesOtherTiles</c>. For anything that must not wall off its neighbours.
/// </summary>
[RegisterComponent]
public sealed partial class KsNavmeshOwnTileOnlyComponent : Component;
