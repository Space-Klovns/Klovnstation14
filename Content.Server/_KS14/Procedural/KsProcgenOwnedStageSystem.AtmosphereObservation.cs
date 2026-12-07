using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageSystem
{
    internal sealed record StandaloneAtmosphereTrial(KsProcgenOwnedStage Stage, KsProcgenInitialAtmosphereReceipt Initial,
        IReadOnlyList<EntityUid> Members, KsProcgenAtmosphereObservationRun Observation);

    /// <summary>A paused result with no interval request needs no running observation.</summary>
    internal string? BeginAtmosphereTrial(KsProcgenOwnedStage stage, GameTick tick, out StandaloneAtmosphereTrial? trial)
    {
        trial = null;
        var binding = stage.Gas;
        var requiredTicks = binding?.Domains.SelectMany(domain => domain.Demands)
            .Where(demand => demand.Profile.Mode != KsProcgenAtmosphereMode.Preserve &&
                demand.Profile.StateRequirement == KsProcgenAtmosphereState.StableAtRest)
            .Select(demand => demand.Profile.ObservationTicks).DefaultIfEmpty(0).Max() ?? 0;
        if (requiredTicks == 0)
            return stage.Request.Utilities?.GasRestrictions.MinimumObservationTicks != null ? "OwnedGasObservationMissing" : null;
        if (stage.InitialAtmosphere is not { } initial || binding == null || initial.BindingHash != binding.BindingHash ||
            stage.AtmosphereObservationPending || stage.AtmosphereObservation != null)
            return "OwnedGasObservationStateInvalid";
        if (!_operations.TryEnter(this))
            return "OwnedStageOperationActive";

        try
        {
            if (InspectScene(stage, stage.MaxSpawnedEntities, out var members, out _) is { } issue)
                return issue;
            foreach (var member in members)
            {
                if (member == stage.MapUid || member == stage.GridUid)
                    continue;
                var id = MetaData(member).EntityPrototype?.ID;
                if (id == null || !(HostedTrialFixtures.Contains(id) || HostStructurePrototypes.Contains(id) ||
                        HostCablePrototypes.Contains(id) || IsStandardHostedAirlock(id) || id == "DoorElectronics"))
                    return "OwnedGasTrialUnsupportedMember";
            }
            var terrain = stage.Scene.Tiles.Select(tile => tile.Cell).ToArray();
            var plan = _ownedAtmosphere.PrepareObservation(stage.GridUid, stage.MapUid, stage.Request, binding,
                initial, terrain, requiredTicks, stage.NativeWork);
            if (plan.PreparationIssue != null)
                return plan.PreparationIssue;
            if (!_hostAtmosphere.KsBeginDetachedPressureTrial(stage.GridUid, stage.MapUid))
                return "HostedGasTrialScopeUnavailable";
            stage.AtmosphereObservationPending = true;
            try
            {
                _maps.SetPaused(stage.MapId, false);
                trial = new(stage, initial, members.AsReadOnly(), new(plan, tick));
            }
            finally
            {
                if (trial == null)
                    EndAtmosphereTrial(stage);
            }
            return null;
        }
        finally { _operations.Exit(this); }
    }

    internal string? ObserveAtmosphereTrial(StandaloneAtmosphereTrial trial, GameTick tick, out bool complete)
    {
        complete = true;
        var stage = trial.Stage;
        if (!stage.AtmosphereObservationPending || !_ownership.Owns(stage) ||
            !ReferenceEquals(stage.InitialAtmosphere, trial.Initial) ||
            !_maps.TryGetMap(stage.MapId, out var map) || map != stage.MapUid || _maps.IsPaused(stage.MapId))
            return "OwnedGasObservationStageDrift";
        var issue = _ownership.InspectMapMembers(stage.MapUid, trial.Members, trial.Members.Count,
            "OwnedGasTrial", out var members, out _, sourceWork: stage.NativeWork);
        if (issue != null || members.Count != trial.Members.Count)
            return issue ?? "OwnedGasObservationStageDrift";

        var result = trial.Observation.Observe(tick);
        if (result == null)
        {
            complete = false;
            return null;
        }
        EndAtmosphereTrial(stage);
        if (result.IssueCode == null && !Verify(stage))
            result = result with { IssueCode = "OwnedGasObservationPausedReadbackFailed" };
        stage.AtmosphereObservation = result;
        return result.IssueCode;
    }

    internal void EndAtmosphereTrial(KsProcgenOwnedStage stage)
    {
        if (!stage.AtmosphereObservationPending)
            return;
        var entered = _operations.TryEnter(this);
        try
        {
            if (_ownership.Owns(stage) && _maps.TryGetMap(stage.MapId, out var map) && map == stage.MapUid)
                _maps.SetPaused(stage.MapId, true);
        }
        finally
        {
            stage.AtmosphereObservationPending = false;
            _hostAtmosphere.KsEndDetachedPressureTrial(stage.GridUid);
            if (entered)
                _operations.Exit(this);
        }
    }
}
