using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Server.Power.Components;
using Content.Shared._KS14.Procedural;
using Robust.Server.GameObjects;
using Robust.Shared.ComponentTrees;
using Robust.Shared.Light;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostedLightingObservation(int Cells, int LitCells, int Rooms, int RoomsMeetingTarget,
    int ActiveLights, int UnpoweredLights, string? IssueCode, IReadOnlyList<KsProcgenRoomLightCoverage> RoomCoverage,
    int PoweredFixtureCount = 0, int EmittingPoweredFixtures = 0)
{
    internal const float MinimumLocalLuminance = 0.1f;
    internal const int MaximumSamplingWork = 1_048_576;
}

public sealed partial class KsProcgenOwnedStageSystem
{
    [Dependency] private LightLevelSystem _hostLightLevels = default!;
    [Dependency] private SharedLightTreeSystem _hostLightTree = default!;

    private KsProcgenHostedLightingObservation AuditHostedLighting(EntityUid grid, EntityUid mapUid,
        IReadOnlyList<EntityUid> members, KsProcgenHostedDraft draft, KsProcgenSourceWorkLedger? sourceWork,
        CancellationToken cancellationToken, IReadOnlySet<EntityUid>? poweredFixtures = null)
    {
        var requested = draft.Proposal.Lighting!.Regions.Where(region =>
            region.Proposal.Status != KsProcgenLightingPlanStatus.NotRequested).ToArray();
        var active = 0;
        var unpowered = 0;
        var cells = 0;
        var lit = 0;
        var met = 0;
        var emittingPoweredFixtures = 0;
        var roomCoverage = new List<KsProcgenRoomLightCoverage>(requested.Length);
        KsProcgenHostedLightingObservation Result(string? issue) =>
            new(cells, lit, requested.Length, met, active, unpowered, issue, roomCoverage.AsReadOnly(),
                poweredFixtures?.Count ?? 0, emittingPoweredFixtures);
        if (!TryComp(mapUid, out MapComponent? map) || !map.LightingEnabled)
            return Result("HostedMapLightingDisabled");
        if (!_hostLightTree.IsAvailable || !HasComp<LightTreeComponent>(mapUid))
            return Result("HostedServerLightTreeUnavailable");

        var regions = draft.Proposal.Themes!.Regions.ToDictionary(region => region.Id, StringComparer.Ordinal);
        var samples = requested.Sum(region => (long) regions[region.RegionId].FloorCells.Count);
        var work = members.Count + samples * Math.Max(1, members.Count);
        if (samples > 4096 || work > KsProcgenHostedLightingObservation.MaximumSamplingWork ||
            sourceWork?.Spend(KsProcgenSourceWorkKind.HostedLightSamplingWork, (int) work) == false)
            return Result("HostedLightSampleBudget");

        foreach (var uid in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryComp(uid, out PointLightComponent? light))
                continue;
            // APCs retain an enabled native point light with zero energy and radius.
            // Only a point light that can contribute to the native tree needs a positive radius.
            var emitting = light.AddToTree && light.Energy > 0f;
            if (light.AddToTree && (!float.IsFinite(light.Energy) || light.Energy < 0f ||
                    emitting && (!float.IsFinite(light.Radius) || light.Radius <= 0f)))
                return Result("HostedLightEmitterInvalid");
            if (TryComp(uid, out ApcPowerReceiverComponent? power) && !power.Powered)
            {
                unpowered++;
                if (emitting)
                    return Result("HostedUnpoweredLightEmitter");
            }
            if (emitting)
            {
                active++;
                if (power?.Powered == true && poweredFixtures?.Contains(uid) == true)
                    emittingPoweredFixtures++;
            }
        }

        var ambient = CompOrNull<MapLightComponent>(mapUid)?.AmbientLightColor ?? MapLightComponent.DefaultColor;
        foreach (var region in requested)
        {
            var floor = regions[region.RegionId].FloorCells;
            var covered = 0;
            foreach (var cell in floor)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var point = new EntityCoordinates(grid, new Vector2(cell.X + 0.5f, cell.Y + 0.5f));
                if (!_hostLightLevels.TryCalculateLightColor(point, out var color))
                    return Result("HostedLightSampleUnavailable");
                var local = color.RGBA - ambient.RGBA;
                if (!float.IsFinite(local.X) || !float.IsFinite(local.Y) || !float.IsFinite(local.Z))
                    return Result("HostedLightSampleInvalid");
                var contribution = _hostLightLevels.ColorToLevel(new Color(local));
                if (contribution >= KsProcgenHostedLightingObservation.MinimumLocalLuminance)
                    covered++;
            }

            var required = KsProcgenLightingPlanner.RequiredLitCells(floor.Count, region.Proposal.RequestedCoverage);
            var coverage = new KsProcgenRoomLightCoverage(region.RegionId, floor.Count, covered, required);
            roomCoverage.Add(coverage);
            cells += coverage.FloorCells;
            lit += coverage.LitCells;
            if (coverage.MeetsTarget)
                met++;
        }
        return Result(met == requested.Length ? null : "HostedLightingCoverageShortfall");
    }
}
