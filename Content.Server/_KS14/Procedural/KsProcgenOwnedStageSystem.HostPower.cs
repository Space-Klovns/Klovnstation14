using System.Linq;
using System.Threading;
using Content.Server.Power.Components;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageSystem
{
    [Dependency] private KsProcgenHostedPowerRunSystem _hostPowerRuns = default!;

    private static readonly HashSet<string> HostedTrialFixtures = new(StringComparer.Ordinal)
    {
        "APCBasic", "SubstationBasic", "SubstationBasicEmpty", "SubstationWallBasic",
        "LightPostSmall", "PoweredLightPostSmall", "PoweredLEDLightPostSmall", "PoweredWarmSmallLight",
        "LightTube", "LedLightTube", "LightBulb",
        "ComputerAlert", "AlertsComputerCircuitboard", "ChairOfficeLight", "Table", "ClosetWallGrey",
        "KsAPCElectronicsEngineering", "SubstationMachineCircuitboard", "MicroManipulatorStockPart",
        "CableMVStack1", "CableHVStack1", "PowerCellSmall", "SolutionRiggable",
        KsProcgenRoomFixtureSystem.HostedDoorProbeActor,
    };

    private string? PrepareHostedPowerScene(EntityUid grid, MapId mapId, EntityUid map, string requestId,
        List<EntityUid> members, EntityUid? source, KsProcgenHostedDraft draft,
        IReadOnlyList<KsProcgenElectricalConnectionState> bindings, IReadOnlySet<EntityUid>? poweredLights,
        KsProcgenHostedDoorPlan? doorPlan, KsProcgenAtmosphereObservationPlan? gasPlan,
        KsProcgenSourceWorkLedger? nativeWork, CancellationToken cancellationToken, out KsProcgenHostedPowerScene? prepared)
    {
        prepared = null;
        var profile = draft.Proposal.Electrical?.Profile;
        if (source == null && gasPlan == null)
            return "HostedGasStableRequestRequired";
        if (source != null && (profile == null || !HasComp<PowerSupplierComponent>(source)))
            return "HostedPowerTrialBindingsUnavailable";
        if (source != null && (bindings.Count > KsProcgenLivePowerSystem.MaximumTargets || profile!.ObservationTicks < 2 ||
            profile.StartupTicks + profile.ObservationTicks > KsProcgenLivePowerSystem.MaximumTicks))
            return "HostedPowerTrialLimits";

        foreach (var uid in members)
        {
            if (uid == map || uid == grid)
                continue;
            var id = MetaData(uid).EntityPrototype?.ID;
            if (id == null || !(HostedTrialFixtures.Contains(id) || HostStructurePrototypes.Contains(id) ||
                    HostCablePrototypes.Contains(id) || HostPowerSourcePrototypes.Contains(id) ||
                    IsStandardHostedAirlock(id) || id == "DoorElectronics" ||
                    HasComp<KsProcgenAreaCellComponent>(uid) || HasComp<KsProcgenEntranceComponent>(uid)))
                return "HostedPowerTrialUnsupportedMember";
        }

        var targets = bindings.Select(binding => new KsProcgenLivePowerTarget(binding.Consumer, binding.Provider,
            Math.Max(binding.ActualNominalWatts, binding.DeclaredNominalWatts ?? 0), source)).ToArray();
        if (targets.Any(target => !float.IsFinite(target.MinimumWatts) || target.MinimumWatts <= 0))
            return "HostedPowerTrialDemandUnavailable";

        var captured = Array.AsReadOnly(members.ToArray());
        prepared = new(mapId, map, grid, requestId, captured, Array.AsReadOnly(targets),
            source == null ? 0 : profile!.StartupTicks, source == null ? 0 : profile!.ObservationTicks,
            MeasureLighting: poweredLights == null ? null : () =>
                AuditHostedLighting(grid, map, captured, draft, nativeWork, cancellationToken, poweredLights),
            PoweredFixtures: poweredLights, DoorPlan: doorPlan, GasPlan: gasPlan);
        return null;
    }
}
