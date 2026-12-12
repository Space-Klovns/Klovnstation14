using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Places the hazards of a raid map that are put in after its tiles are locked: turrets and their control room,
///         tripwires, hot rooms. See <see cref="KsRaidZone.Turrets"/> and its siblings.
/// </summary>
public sealed partial class KsRaidHazardSystem : EntitySystem
{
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
}
