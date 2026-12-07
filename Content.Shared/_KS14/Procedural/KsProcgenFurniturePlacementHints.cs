using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>Soft search ordering only; native facing, support and clean access still decide legality.</summary>
internal static class KsProcgenFurniturePlacementHints
{
    internal static bool PrefersWall(KsProcgenResolvedAssembly assembly, KsProcgenResolvedAssemblyMember member) =>
        member.Entry.Role == KsProcgenEntityRole.Equipment || assembly.Relations.Any(relation =>
            relation.Kind == KsProcgenRelationKind.OnSurface && relation.Target == member.Id &&
            assembly.Members.Any(subject => subject.Id == relation.Subject && subject.Entry.Role == KsProcgenEntityRole.Equipment));

    internal static bool RearWall(Vector2i cell, int turn, IReadOnlySet<Vector2i> walls) =>
        walls.Contains(cell - KsProcgenInteractionFacingPlanner.RotateFootprintOffset(new(0, -1), turn));

    internal static bool BesideWall(Vector2i cell, IReadOnlySet<Vector2i> walls) =>
        walls.Contains(cell + new Vector2i(1, 0)) || walls.Contains(cell + new Vector2i(-1, 0)) ||
        walls.Contains(cell + new Vector2i(0, 1)) || walls.Contains(cell + new Vector2i(0, -1));
}
