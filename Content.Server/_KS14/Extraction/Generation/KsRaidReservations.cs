using Content.Server._KS14.Extraction.Hazards;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Security;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     What a placement step keeps clear of a raid map: the one place that gathers the reserved tiles of the
///         insertions, extractions, plant, corridor lights, security fixtures and hazards.
/// </summary>
/// <remarks>
///     Callers name the sources in the order the tiles enter the set; random picks iterate these sets, so the
///         order is part of the seed contract.
/// </remarks>
public enum KsRaidReserve
{
    /// <summary>What the hazards keep clear: turrets, tripwire beams, hot rooms, breach edges and islands.</summary>
    Hazards,

    Insertions,
    Extractions,

    /// <summary>The power plant's generator and injector.</summary>
    Plant,

    CorridorLights,

    /// <summary>Security fixtures and the fields between generators.</summary>
    Security,

    /// <summary>The district power grid's strips, with their lead tiles.</summary>
    PowerGrid,
}

public sealed partial class KsRaidReservations : EntitySystem
{
    [Dependency] private EntityQuery<KsRaidHazardComponent> _hazardQuery = default!;
    [Dependency] private EntityQuery<KsRaidPowerComponent> _powerQuery = default!;
    [Dependency] private EntityQuery<KsRaidSecurityComponent> _securityQuery = default!;
    [Dependency] private EntityQuery<KsRaidPowerGridComponent> _powerGridQuery = default!;

    /// <summary>
    ///     A new set holding the tiles of each of <paramref name="sources"/>, added in the order given. A source
    ///         whose component is not on the raid map yet adds nothing.
    /// </summary>
    public HashSet<Vector2i> Collect(Entity<KsRaidMapComponent> raidMap, params KsRaidReserve[] sources)
    {
        var reserved = new HashSet<Vector2i>();
        foreach (var source in sources)
        {
            switch (source)
            {
                case KsRaidReserve.Hazards:
                    if (_hazardQuery.TryComp(raidMap.Owner, out var hazardComponent))
                        reserved.UnionWith(hazardComponent.ReservedTiles);
                    break;
                case KsRaidReserve.Insertions:
                    reserved.UnionWith(raidMap.Comp.InsertionTiles);
                    break;
                case KsRaidReserve.Extractions:
                    reserved.UnionWith(raidMap.Comp.ExtractionTiles);
                    break;
                case KsRaidReserve.Plant:
                    if (_powerQuery.TryComp(raidMap.Owner, out var plantComponent))
                        reserved.UnionWith(plantComponent.PlantTiles);
                    break;
                case KsRaidReserve.CorridorLights:
                    if (_powerQuery.TryComp(raidMap.Owner, out var lightComponent))
                        reserved.UnionWith(lightComponent.CorridorLightTiles);
                    break;
                case KsRaidReserve.PowerGrid:
                    if (_powerGridQuery.TryComp(raidMap.Owner, out var powerGridComponent))
                        reserved.UnionWith(powerGridComponent.ReservedTiles);
                    break;
                case KsRaidReserve.Security:
                    if (_securityQuery.TryComp(raidMap.Owner, out var securityComponent))
                        reserved.UnionWith(securityComponent.ReservedTiles);
                    break;
            }
        }

        return reserved;
    }
}
