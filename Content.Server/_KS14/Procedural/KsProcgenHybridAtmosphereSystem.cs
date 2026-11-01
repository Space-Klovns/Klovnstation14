using System.Globalization;
using System.Linq;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

/// <summary>Bind the original gas contract to actual combined airflow, then fill under its actual owner.</summary>
public sealed partial class KsProcgenHybridAtmosphereSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private KsProcgenOwnedAtmosphereSystem _gas = default!;
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    private static readonly (Vector2i Offset, AtmosDirection Direction)[] Cardinal =
        [(new(0, 1), AtmosDirection.North), (new(1, 0), AtmosDirection.East),
         (new(0, -1), AtmosDirection.South), (new(-1, 0), AtmosDirection.West)];

    internal string? InitializeOrVerify(KsProcgenHybridStage stage, bool afterMapInitialization,
        out KsProcgenInitialAtmosphereReceipt? receipt)
    {
        receipt = null;
        if (!HasGas(stage)) return null;
        if (!_ownership.Owns(stage)) return "HybridGasStageNotOwned";
        if (stage.Request.Utilities?.GasRestrictions.MinimumObservationTicks != null ||
            Profiles(stage).Any(profile => profile.Requirement == KsProcgenAtmosphereRequirement.Required &&
                profile.StateRequirement == KsProcgenAtmosphereState.StableAtRest))
            return "HybridGasStabilityUnsupported";
        var terrain = stage.Rooms.SelectMany(room => room.Instance.Terrain.Tiles.Select(tile => tile.Cell))
            .Concat(stage.Generated.SelectMany(part => part.Scene.Tiles.Select(tile => tile.Cell)))
            .Distinct().OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray();
        if (!afterMapInitialization && stage.InitialAtmosphere == null)
            return stage.InitializationPhase == KsProcgenStageInitializationPhase.Uninitialized ? null : "HybridGasReceiptMissing";
        if (stage.Gas == null)
        {
            if (!stage.GeneratedWork.SpendGas(terrain.Length)) return "HybridGasWorkBudget";
            var issue = _atmosphere.KsPrepareProcgenGas(stage.GridUid, terrain, out var states);
            if (issue != null) return issue;
            if (!_ownership.Owns(stage)) return "HybridGasStageNotOwned";
            issue = Bind(stage, states, out var binding);
            if (issue != null) return issue;
            stage.Gas = binding;
        }
        if (!stage.GeneratedWork.SpendGas(terrain.Length)) return "HybridGasWorkBudget";
        return _gas.InitializeOrVerify(stage, stage.GridUid, stage.Request, stage.Gas!, stage.InitialAtmosphere,
            terrain, afterMapInitialization, out receipt);
    }

    private static IEnumerable<KsProcgenAtmosphereProfile> Profiles(KsProcgenHybridStage stage) =>
        new[] { stage.Request.Atmosphere, stage.ThemeAtmosphere }
            .Concat(stage.Request.Utilities?.GasAssignments.Select(assignment => assignment.Profile) ?? [])
            .Where(profile => profile != null).Select(profile => profile!);

    private static bool HasGas(KsProcgenHybridStage stage)
    {
        if (Profiles(stage).Any()) return true;
        var utility = stage.Request.Utilities;
        var restrictions = utility?.GasRestrictions;
        return utility?.GasWriteCells != null || restrictions?.AllowedModes != null || restrictions?.AllowedGases != null ||
            restrictions?.MinimumPressureKPa != null || restrictions?.MaximumPressureKPa != null ||
            restrictions?.MinimumTemperatureKelvin != null || restrictions?.MaximumTemperatureKelvin != null ||
            restrictions?.MinimumObservationTicks != null;
    }

    private static string? Bind(KsProcgenHybridStage stage, IReadOnlyList<KsProcgenAtmosCellState> states,
        out KsProcgenGasBindingResult? binding)
    {
        binding = null;
        var cells = states.Where(state => state.OwnedMixture).ToDictionary(state => state.Cell);
        var remaining = cells.Keys.ToHashSet(); var domains = new List<KsProcgenGasDomainTarget>();
        var ordered = remaining.OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray();
        foreach (var root in ordered)
        {
            if (!remaining.Remove(root)) continue;
            var members = new List<Vector2i>(); var pending = new Queue<Vector2i>(); pending.Enqueue(root);
            while (pending.TryDequeue(out var cell))
            {
                if (!stage.GeneratedWork.SpendGas()) return "HybridGasWorkBudget";
                members.Add(cell);
                foreach (var (offset, direction) in Cardinal)
                {
                    if (!stage.GeneratedWork.SpendGas()) return "HybridGasWorkBudget";
                    if ((cells[cell].OpenDirections & direction) == 0) continue;
                    var neighbor = cell + offset;
                    if (!cells.TryGetValue(neighbor, out var state)) continue; // The common validator diagnoses required/preferred leakage.
                    if ((state.OpenDirections & direction.GetOpposite()) == 0) return "HybridGasAsymmetricEdge";
                    if (remaining.Remove(neighbor)) pending.Enqueue(neighbor);
                }
            }
            domains.Add(new("Gas/" + domains.Count.ToString(CultureInfo.InvariantCulture), members.AsReadOnly()));
            if (domains.Count > 4096) return "HybridGasDomainBudget";
        }
        var rooms = new List<KsProcgenGasRoomTarget>();
        foreach (var room in stage.Rooms)
            rooms.Add(new("Source/" + room.OwnerId, Array.AsReadOnly(room.Instance.Terrain.Tiles.Select(tile => tile.Cell).ToArray()), stage.ThemeAtmosphere));
        for (var index = 0; index < stage.Generated.Count; index++)
        foreach (var region in stage.Generated[index].Proposal.Themes!.Regions)
            rooms.Add(new("Generated/" + index.ToString(CultureInfo.InvariantCulture) + "/" + region.Id,
                region.FloorCells, stage.ThemeAtmosphere));
        if (rooms.Count > 256) return "HybridGasRoomBudget";
        binding = KsProcgenGasBindings.Bind(stage.Request, rooms.AsReadOnly(), domains.AsReadOnly(),
            maximumWork: Math.Min(1_000_000, stage.GeneratedWork.RemainingGasWork), themeProfile: stage.ThemeAtmosphere);
        if (!stage.GeneratedWork.SpendGas(binding.Work)) return "HybridGasWorkBudget";
        return binding.Status == KsProcgenGasBindingStatus.Bound ? null : binding.Issue!.Code;
    }
}
