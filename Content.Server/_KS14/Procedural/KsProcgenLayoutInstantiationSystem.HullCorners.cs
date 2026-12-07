using System.Linq;
using System.Threading;
using Content.Server.Atmos.Components;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;
using Content.Shared.Doors.Components;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenLayoutInstantiationSystem
{
    internal string? InspectHullCorners(Entity<MapGridComponent> grid, IReadOnlyList<KsProcgenSelectedRoomInstance> rooms,
        IReadOnlyList<EntityUid> members, KsProcgenSourceWorkLedger? work, CancellationToken cancellationToken,
        IEnumerable<Vector2i>? requiredCorners = null, IReadOnlyList<Vector2i>? unbuiltResidual = null)
    {
        var required = requiredCorners?.ToHashSet();
        if (rooms.Count == 0 && required?.Count is not > 0)
            return null;

        var blockers = new HashSet<Vector2i>();
        foreach (var member in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryComp(member, out AirtightComponent? airtight) || !airtight.AirBlocked ||
                airtight.AirBlockedDirection != AtmosDirection.All || HasComp<DoorComponent>(member) ||
                !TryComp(member, out TransformComponent? transform) || !transform.Anchored || transform.ParentUid != grid.Owner)
                continue;

            var position = transform.LocalPosition;
            if (!ValidFixtureBound(position.X) || !ValidFixtureBound(position.Y))
                continue;
            var cell = new Vector2i((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y));
            if (MathF.Abs(position.X - cell.X - 0.5f) > 0.01f || MathF.Abs(position.Y - cell.Y - 0.5f) > 0.01f)
                continue;
            if (_footprintMaps.GetTileRef(grid.Owner, grid.Comp, cell).Tile.TypeId != 0)
                blockers.Add(cell);
        }
        if (required != null && !required.IsSubsetOf(blockers))
            return "MissingCardinalHullCorner";

        var pending = unbuiltResidual?.ToHashSet();
        foreach (var room in rooms)
        foreach (var tile in room.Instance.Terrain.Tiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (work?.Spend(KsProcgenSourceWorkKind.FloorProbes) == false)
                return "SourceHullCornerBudget";
            if (blockers.Contains(tile.Cell))
                continue;
            foreach (var corner in KsProcgenHullCorners.Find(tile.Cell, blockers))
            {
                // A tiled diagonal cell can be another interior. An unbuilt hybrid residual is
                // provisional and must pass this check again against the complete scene.
                if (pending?.Contains(corner) != true && _footprintMaps.GetTileRef(grid.Owner, grid.Comp, corner).Tile.TypeId == 0)
                    return "MissingCardinalHullCorner";
            }
        }
        return null;
    }
}
