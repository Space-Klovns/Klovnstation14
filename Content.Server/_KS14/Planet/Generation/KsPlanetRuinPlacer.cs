using System.Linq;
using Content.Shared._KS14.Planet;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     Picks a planet's ruins and where they go, for the whole planet at once and without any terrain.
/// </summary>
internal static class KsPlanetRuinPlacer
{
    private sealed record Ruin(ProtoId<KsPlanetRuinPrototype> Id, KsPlanetRuinPrototype Prototype, float Weight);

    private const int RuinMargin = 4;
    private const int RuinCellSize = 512;
    private const int PlacementTries = 40;

    public static List<KsPlanetRuinPlacement> Place(KsPlanetPrototype proto, KsPlanetSurface surface, IPrototypeManager prototypes)
    {
        var placed = new List<KsPlanetRuinPlacement>();
        var ruins = proto.Ruins.Select(r => new Ruin(r.Key, prototypes.Index(r.Key), r.Value)).ToList();
        var maxRuins = Math.Max(proto.MinRuins, proto.MaxRuins);

        if (ruins.Count == 0 || maxRuins <= 0)
            return placed;

        // At most one ruin per cell, so ruins spread out and never overlap.
        var random = new Random(surface.Seed ^ 0x5EED21);
        var cellsX = Math.Max(1, surface.Width / RuinCellSize);
        var cellsY = Math.Max(1, surface.Height / RuinCellSize);
        var cells = Enumerable.Range(0, cellsX * cellsY).OrderBy(_ => random.Next()).ToList();
        var count = random.Next(proto.MinRuins, maxRuins + 1);
        var totalWeight = ruins.Sum(r => r.Weight);
        var cellWidth = surface.Width / cellsX;
        var cellHeight = surface.Height / cellsY;

        foreach (var cell in cells)
        {
            if (placed.Count >= count)
                break;

            var ruin = Pick(ruins, totalWeight, random);
            var halfX = ruin.Prototype.Footprint.X / 2 + RuinMargin;
            var halfY = ruin.Prototype.Footprint.Y / 2 + RuinMargin;

            if (halfX * 2 >= cellWidth || halfY * 2 >= cellHeight)
                continue;

            var cellOrigin = new Vector2i(cell % cellsX * cellWidth, cell / cellsX * cellHeight);

            if (!TryFindSpot(surface, ruin, cellOrigin, new Vector2i(cellWidth, cellHeight), new Vector2i(halfX, halfY), random, out var centre))
                continue;

            var box = Box2i.FromDimensions(centre - ruin.Prototype.Footprint / 2, ruin.Prototype.Footprint);
            placed.Add(new KsPlanetRuinPlacement(placed.Count, ruin.Id, box.Translated(surface.Origin), centre + surface.Origin, random.Next()));
        }

        return placed;
    }

    private static Ruin Pick(List<Ruin> ruins, float totalWeight, Random random)
    {
        var pick = random.NextSingle() * totalWeight;

        foreach (var ruin in ruins)
        {
            pick -= ruin.Weight;

            if (pick <= 0f)
                return ruin;
        }

        return ruins[^1];
    }

    /// <summary>
    ///     A centre inside a cell, clear of its edges, as far from the station as the ruin wants to be.
    /// </summary>
    private static bool TryFindSpot(
        KsPlanetSurface surface,
        Ruin ruin,
        Vector2i cellOrigin,
        Vector2i cellSize,
        Vector2i half,
        Random random,
        out Vector2i centre)
    {
        for (var attempt = 0; attempt < PlacementTries; attempt++)
        {
            centre = cellOrigin + new Vector2i(
                random.Next(half.X, cellSize.X - half.X),
                random.Next(half.Y, cellSize.Y - half.Y));
            var distance = surface.StationDistance(centre.X, centre.Y);

            if (distance >= ruin.Prototype.MinStationDistance && distance <= ruin.Prototype.MaxStationDistance)
                return true;
        }

        centre = default;
        return false;
    }
}
