using Content.Server.Atmos.Components;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Atmos;

namespace Content.Server._KS14.Flood.Biomass;

/// <inheritdoc/>
public sealed partial class KsFloodBuildingSystem : KsSharedFloodBuildingSystem
{
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private EntityQuery<AirtightComponent> _airtightQuery = default!;

    /// <inheritdoc/>
    protected override AtmosDirection GetAirtightSides(EntityUid uid)
    {
        return _airtightQuery.TryComp(uid, out var airtightComponent)
            ? (AtmosDirection)airtightComponent.InitialAirBlockedDirection
            : AtmosDirection.Invalid;
    }

    /// <inheritdoc/>
    public override bool HasReachedStage(EntityUid builderUid, int stage)
        => _hiveSystem.GetState().Stage >= stage;
}
