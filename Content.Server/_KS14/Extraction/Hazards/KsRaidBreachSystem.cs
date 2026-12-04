using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Carves breached compartments out of a raid map's layout, before its tiles are locked. See
///         <see cref="KsRaidZone.Breaches"/>.
/// </summary>
public sealed partial class KsRaidBreachSystem : EntitySystem
{
    /// <summary>
    ///     Cuts the breaches the theme asks for out of the layout. It may only shrink the layout, never split it.
    /// </summary>
    public void Carve(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
    }
}
