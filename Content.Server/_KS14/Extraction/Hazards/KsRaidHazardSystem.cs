using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Places the hazards of a raid map that are put in after its tiles are locked: turrets and their control room,
///         tripwires, hot rooms. See <see cref="KsRaidZone.Turrets"/> and its siblings.
/// </summary>
public sealed partial class KsRaidHazardSystem : EntitySystem
{
    /// <summary>
    ///     What turns a tile direction into the rotation of a sprite that faces it.
    /// </summary>
    internal static readonly Angle WorldVecOffset = KsTileMath.FacingOffset;

    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    ///     Places every hazard the theme asks for, after the power plant and the security fixtures and before the
    ///         population, which keeps off <see cref="KsRaidHazardComponent.ReservedTiles"/>. Never fails the attempt:
    ///         a hazard that finds no site places fewer.
    /// </summary>
    public void Place(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        var hazardComponent = EnsureComp<KsRaidHazardComponent>(raidMap.Owner);

        // Turrets first: tripwires and the population keep off their tiles.
        PlaceTurrets(raidMap, grid, theme, hazardComponent, random);
        PlaceTripwires(raidMap, grid, theme, hazardComponent, random);
        PlaceHotRooms(raidMap, grid, theme, hazardComponent, random);
    }

    /// <summary>
    ///     Walks the groups in order, drawing each group's count from <paramref name="random"/> before
    ///         <paramref name="placeGroup"/> places that many, and tallies what was placed per zone. A group's count is
    ///         drawn whatever the earlier groups came to, so the random stream does not depend on them.
    /// </summary>
    /// <param name="settingsOfZone">The zone's settings, or null if the zone has none: its groups draw nothing.</param>
    /// <param name="placeGroup">Places up to the count in the group; returns how many it placed.</param>
    private static Dictionary<int, int> PlacePerGroup<TSettings>(
        List<(int Zone, List<int> Rooms)> groups,
        Func<int, TSettings?> settingsOfZone,
        System.Random random,
        Func<int, TSettings, int, int> placeGroup)
        where TSettings : KsRaidPerGroupSettings
    {
        var perZone = new Dictionary<int, int>();
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            var zone = groups[groupIndex].Zone;
            if (settingsOfZone(zone) is not { } settings)
                continue;

            var placed = placeGroup(groupIndex, settings, settings.Roll(random));
            if (placed > 0)
                perZone[zone] = perZone.GetValueOrDefault(zone) + placed;
        }

        return perZone;
    }

    private static string DescribePerZone(Dictionary<int, int> perZone)
    {
        return string.Join(", ", perZone.OrderBy(pair => pair.Key).Select(pair => $"zone {pair.Key}: {pair.Value}"));
    }

    private static int GetChebyshev(Vector2i first, Vector2i second)
    {
        return KsTileMath.Chebyshev(first, second);
    }

    /// <summary>
    ///     Spawns <paramref name="prototype"/> on <paramref name="tile"/> and anchors it; for the hazards of this system
    ///         that place a fixture (see <see cref="KsRaidHazardPlacement"/>).
    /// </summary>
    private EntityUid SpawnAnchored(Entity<MapGridComponent> grid, EntProtoId prototype, Vector2i tile, Angle rotation)
    {
        return KsRaidHazardPlacement.SpawnAnchored(EntityManager, _mapSystem, _transformSystem, grid, prototype, tile, rotation);
    }
}
