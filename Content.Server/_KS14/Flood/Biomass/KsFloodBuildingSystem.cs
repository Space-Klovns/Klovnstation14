using Content.Server.Atmos.Components;
using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Biomass;

namespace Content.Server._KS14.Flood.Biomass;

/// <inheritdoc/>
public sealed partial class KsFloodBuildingSystem : KsSharedFloodBuildingSystem
{
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private EntityQuery<AirtightComponent> _airtightQuery = default!;

    /// <inheritdoc/>
    /// <remarks>
    /// Only the server knows what is airtight, so a client can mispredict a build there.
    /// </remarks>
    public override bool BlocksGrowth(EntityUid uid)
        => _airtightQuery.HasComp(uid) || base.BlocksGrowth(uid);

    /// <inheritdoc/>
    public override bool HasReachedStage(EntityUid builderUid, int stage)
        => _hiveSystem.GetState().Stage >= stage;
}
