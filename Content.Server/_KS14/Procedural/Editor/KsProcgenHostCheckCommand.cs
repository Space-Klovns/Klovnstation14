using System.Globalization;
using System.Linq;
using Content.Server.Administration;
using Content.Shared._KS14.Procedural;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenHostCheckCommand : LocalizedEntityCommands
{
    [Dependency] private KsProcgenAreaSnapshotSystem _areas = default!;
    [Dependency] private KsProcgenHostSnapshotSystem _hosts = default!;
    [Dependency] private KsProcgenOwnedStageSystem _owned = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private KsProcgenHostedJobSystem _jobs = default!;
    public override string Command => "ksprocgen_host_check";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args is ["cancel"])
        {
            if (_jobs.Cancel(shell.Player))
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-cancelling"));
            else
                ReportIssue(shell, "HostedJobMissing");
            return;
        }

        var seed = 0;
        if (args.Length is not (2 or 4 or 5 or 6) || args.Length >= 5 && args[4] is not ("plan" or "capture" or "roundtrip" or "stage" or "operate" or "observe-gas") ||
            args.Length == 6 && args[4] is not ("stage" or "operate") ||
            args.Length == 5 && args[4] == "operate" ||
            !NetEntity.TryParse(args[0], out var netGrid) ||
            !EntityManager.TryGetEntity(netGrid, out var grid) || grid == null ||
            args.Length >= 4 && !int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out seed))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_host_check-help"));
            return;
        }
        EntityUid? actor = null;
        if (args.Length == 6 && (!NetEntity.TryParse(args[5], out var netActor) ||
            !EntityManager.TryGetEntity(netActor, out actor) || actor == null))
        {
            ReportIssue(shell, args[4] == "operate" ? "HostedPowerTrialSourceNotFound" : "HostCheckActorNotFound");
            return;
        }
        if (_operations.Active)
        {
            ReportIssue(shell, "SceneOperationActive");
            return;
        }

        var paint = _areas.Snapshot(grid.Value, args[1]);
        if (paint.Status is not (KsProcgenStatus.Success or KsProcgenStatus.NoOp))
        {
            ReportIssue(shell, paint.Issue?.Code ?? "HostCheckInvalidPaint");
            return;
        }
        if (args.Length == 2)
        {
            var candidates = paint.Blobs.Where(blob => blob.Entrances.Count != 0).ToArray();
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-blobs", ("count", candidates.Length)));
            foreach (var candidate in candidates.Take(32))
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-blob", ("blob", candidate.Id),
                    ("cells", candidate.Cells.Count), ("ports", candidate.Entrances.Count)));
            return;
        }
        var blob = paint.Blobs.SingleOrDefault(candidate => candidate.Id == args[2]);
        if (blob == null || blob.Entrances.Count == 0)
        {
            ReportIssue(shell, "HostCheckEntranceBlobRequired");
            return;
        }

        var request = blob.CreateRequest(seed);
        if (!_hosts.TryCapture(grid.Value, request, out var snapshot, out var issue))
        {
            ReportIssue(shell, issue!.Code);
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-snapshot", ("tiles", snapshot!.Terrain.Count),
            ("clean", snapshot.RouteContext.CleanHostCells.Count), ("members", snapshot.ScannedMembers),
            ("probes", snapshot.FixtureCellProbes), ("ports", snapshot.Ports.Count)));
        var wiring = snapshot.Electrical;
        if (wiring.Cables.Count != 0 || wiring.Converters.Count != 0 || wiring.Receivers.Count != 0 || wiring.Terminals.Count != 0)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-electrical-inventory",
                ("candidates", wiring.Candidates.Count), ("ambiguous", wiring.AmbiguousCableCells),
                ("landings", wiring.ConverterLandings), ("converters", wiring.Converters.Values.Sum()),
                ("receivers", wiring.Receivers.Values.Sum()), ("terminals", wiring.Terminals.Values.Sum())));
        foreach (var port in snapshot.Ports.Take(16))
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-port", ("port", port.Id),
                ("clearThreshold", port.ClearThresholds), ("supportedThreshold", port.SupportedThresholds), ("threshold", port.Thresholds),
                ("doorThresholds", port.DoorThresholds),
                ("clearOutside", port.ClearOutsideApproaches), ("supportedOutside", port.SupportedOutsideApproaches), ("outside", port.OutsideApproaches)));

        if (blob.ConnectionContract?.Configurations.Any(configuration =>
                configuration.Mode == KsProcgenEntranceConnectionMode.ExactComponents &&
                configuration.IsolationScope == KsProcgenEntranceIsolationScope.RequestNetwork) == true)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-incomplete-context"));

        if (args.Length >= 5)
        {
            InspectDraft(shell, grid.Value, args[1], seed, paint.SnapshotHash, blob, snapshot, args[4], actor);
            return;
        }

        var result = KsProcgenGroupFloorPlanner.Select(request, snapshot.RouteContext);
        if (result.Accepted is not { } proposal)
        {
            ReportIssue(shell, result.Issue?.Code ?? result.Status.ToString());
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-plan", ("configuration", proposal.Analysis!.ConfigurationId!),
            ("cells", proposal.FloorCells.Count), ("networks", proposal.Regions.Count), ("expansions", result.ExpandedCells)));
    }

    private void InspectDraft(IConsoleShell shell, EntityUid grid, string hostKey, int seed, ulong paintHash,
        KsProcgenAreaBlob blob, KsProcgenHostSnapshot before, string operation, EntityUid? actor)
    {
        KsProcgenHostedDraft? draft = null;
        KsProcgenIssue? issue;
        if (operation is not ("stage" or "operate" or "observe-gas") && !_owned.TryBuildHostedDraft(blob, seed, before, out draft, out issue))
        {
            ReportIssue(shell, issue!.Code);
            return;
        }
        KsProcgenHostGridImage? image = null;
        if (operation != "plan" && !_hosts.TryCaptureGridImage(before, out image, out issue))
        {
            ReportIssue(shell, issue!.Code);
            return;
        }
        var freshPaint = _areas.Snapshot(grid, hostKey);
        if (freshPaint.Status != KsProcgenStatus.Success || freshPaint.SnapshotHash != paintHash)
        {
            ReportIssue(shell, "HostDraftPaintDrift");
            return;
        }
        if (!_hosts.TryCapture(grid, blob.CreateRequest(seed), out var after, out issue))
        {
            ReportIssue(shell, issue!.Code);
            return;
        }
        if (!before.Matches(after!))
        {
            ReportIssue(shell, "HostDraftContextDrift");
            return;
        }
        if (operation is "stage" or "operate" or "observe-gas")
        {
            void ReportStep(KsProcgenHostedSearchStep step) => ReportHostedStep(shell, image!, step);
            var queued = operation is "operate" or "observe-gas"
                ? _jobs.TryStartOperation(shell.Player, blob, seed, before, image!, hostKey, paintHash, actor, ReportStep,
                    () => shell.WriteLine(Loc.GetString(operation == "operate"
                        ? "cmd-ksprocgen_host_check-power-trial-started" : "cmd-ksprocgen_host_check-gas-trial-started")),
                    result => ReportOperation(shell, result), out issue)
                : _jobs.TryStart(shell.Player, blob, seed, before, image!, hostKey, paintHash, actor, ReportStep, out issue);
            if (queued)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-queued"));
            else
                ReportIssue(shell, issue!.Code);
            return;
        }

        if (operation == "roundtrip" &&
            !_owned.TryRoundTripHostedGrid(blob.CreateRequest(seed), before, image!, hostKey, paintHash, out issue, out _))
        {
            ReportIssue(shell, issue!.Code);
            return;
        }

        ReportDraft(shell, draft!, image, operation, null);
    }

    private void ReportOperation(IConsoleShell shell, KsProcgenHostedPowerResult result)
    {
        if (result.Identity is not { } identity || result.IssueCode != null || result.Observation == null && result.Gas == null)
        {
            ReportIssue(shell, result.IssueCode ?? "HostedPowerTrialObservationUnavailable");
            return;
        }
        if (result.Observation is { } observation)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-power-trial-result",
                ("identity", identity.Fingerprint()), ("samples", observation.Samples),
                ("loads", observation.Deliveries.Count), ("sourceBacked", result.SourceBackedLoads)));
        else
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-gas-trial-result", ("identity", identity.Fingerprint())));
        if (result.Lighting is { } lighting && result.Observation is { } power)
        {
            var light = lighting.Latest;
            shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-light-window",
                ("met", lighting.SamplesMeetingTargets), ("sampled", lighting.Samples), ("total", power.Samples)));
            shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-light-coverage", ("lit", light.LitCells),
                ("cells", light.Cells), ("met", light.RoomsMeetingTarget), ("rooms", light.Rooms)));
            shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-light-emitters",
                ("emitting", light.EmittingPoweredFixtures), ("total", light.PoweredFixtureCount)));
            if (lighting.IssueCode is { } issue)
                shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-light-issue", ("issue", issue)));
            foreach (var room in light.RoomCoverage)
            {
                shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-light-room", ("room", room.RoomId),
                    ("lit", room.LitCells), ("cells", room.FloorCells), ("required", room.RequiredLitCells),
                    ("missing", room.MissingLitCells)));
            }
        }
        if (result.Gas is { } gas)
        {
            shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-gas", ("required", gas.RequiredTicks),
                ("ticks", gas.ObservedTicks), ("cycles", gas.Cycles),
                ("result", gas.IssueCode ?? Loc.GetString("ks-procgen-hosted-operating-gas-stable"))));
            foreach (var domain in gas.Domains ?? [])
                shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-gas-domain", ("domain", domain.DomainId),
                    ("cells", domain.Cells), ("moles", domain.TotalMoles.ToString("0.###", CultureInfo.InvariantCulture)),
                    ("pressure", domain.PeakPressureErrorKPa.ToString("0.####", CultureInfo.InvariantCulture)),
                    ("temperature", domain.PeakTemperatureErrorKelvin?.ToString("0.####", CultureInfo.InvariantCulture) ?? "-"),
                    ("fraction", domain.PeakMoleFractionError?.ToString("0.######", CultureInfo.InvariantCulture) ?? "-")));
        }

        foreach (var door in result.Doors ?? [])
        {
            var label = door.PortId is { } port
                ? Loc.GetString("ks-procgen-hosted-operating-door-port", ("port", port))
                : Loc.GetString("ks-procgen-hosted-operating-door-generated");
            shell.WriteLine(Loc.GetString("ks-procgen-hosted-operating-door", ("door", label),
                ("x", door.Threshold.X), ("y", door.Threshold.Y),
                ("ticks", door.Ticks), ("result", door.IssueCode ?? Loc.GetString("ks-procgen-hosted-operating-door-observed"))));
        }
    }

    private void ReportHostedStep(IConsoleShell shell, KsProcgenHostGridImage image, KsProcgenHostedSearchStep step)
    {
        if (step.Attempt is { IssueCode: { } reason } attempt)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-candidate-rejected",
                ("ordinal", attempt.CandidateOrdinal + 1), ("reason", reason), ("allocations", attempt.Allocations),
                ("imageCharacters", attempt.ImageCharacters), ("references", attempt.ReferenceNodes)));
        if (step.Result == null)
            return;
        if (step.Result.Issue is { } issue)
            ReportIssue(shell, issue.Code);
        else
            ReportDraft(shell, step.Result.Draft!, image, "stage", step.Result.Observations);
    }

    private void ReportDraft(IConsoleShell shell, KsProcgenHostedDraft draft, KsProcgenHostGridImage? image,
        string operation, KsProcgenHostedStageObservations? observations)
    {
        var before = draft.Host;
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-draft",
            ("hash", draft.SemanticHash.ToString("x16", CultureInfo.InvariantCulture)),
            ("configuration", draft.Scene.AccessTopology!.ConfigurationId),
            ("rooms", draft.Rooms), ("tiles", draft.Scene.Tiles.Count), ("entities", draft.Scene.EntityCount),
            ("existing", draft.ExistingTiles), ("blocked", draft.ObstructedTiles), ("anchors", draft.OccupiedAnchorCells),
            ("unknown", draft.UnclassifiedBoundaryCells)));
        if (image != null)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-image", ("hash", image.Sha256),
                ("members", image.Members), ("initialized", image.InitializedMembers),
                ("nodes", image.Nodes), ("characters", image.Characters)));
        if (draft.Proposal.Electrical is { } electrical)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-electrical-draft",
                ("reused", electrical.Cables.Count(cable => before.Electrical.Candidates.Contains((cable.Cell, cable.Voltage)))),
                ("placed", electrical.Cables.Count(cable => !before.Electrical.Candidates.Contains((cable.Cell, cable.Voltage))))));
        if (operation == "roundtrip")
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-roundtrip"));
        if (observations is { } stage)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage", ("identity", stage.Identity.Fingerprint())));
        var access = observations?.Access;
        if (access is { IssueCode: { } accessIssue })
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-access-unverified", ("reason", accessIssue),
                ("cells", access.CleanDomainCells), ("protected", access.ProtectedCells)));
        else if (access != null)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-access", ("cells", access.CleanDomainCells),
                ("protected", access.ProtectedCells), ("ports", access.Ports), ("networks", access.Networks),
                ("expansions", access.ExpandedCells)));
        if (observations?.Atmosphere is { } gas)
        {
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-gas", ("domains", gas.DraftDomains),
                ("open", gas.OpenBoundaryDomains), ("shared", gas.SharedHostDomains), ("assigned", gas.AssignedDomains),
                ("omissions", gas.Omissions), ("filled", gas.VerifiedMixtureCells)));
            if (gas.IssueCode is { } gasIssue)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-gas-unverified", ("reason", gasIssue)));
        }
        if (observations?.Electrical is { } electricalObservation)
        {
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-electrical", ("cables", electricalObservation.CableCells),
                ("devices", electricalObservation.Converters), ("providers", electricalObservation.Providers),
                ("networks", electricalObservation.Networks), ("work", electricalObservation.Work)));
            if (electricalObservation.IssueCode is { } electricalIssue)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-electrical-unverified", ("reason", electricalIssue)));
            ReportForecast(shell, electricalObservation.Nominal);
            ReportForecast(shell, electricalObservation.DeclaredPeak);
        }
        if (observations?.Lighting is { } lighting)
        {
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-lighting", ("lit", lighting.LitCells),
                ("cells", lighting.Cells), ("met", lighting.RoomsMeetingTarget), ("rooms", lighting.Rooms),
                ("lights", lighting.ActiveLights), ("unpowered", lighting.UnpoweredLights),
                ("minimum", KsProcgenHostedLightingObservation.MinimumLocalLuminance)));
            if (lighting.IssueCode is { } lightingIssue)
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-lighting-issue", ("reason", lightingIssue)));
        }
        if (observations?.ActorAccess is { } actorAccess)
        {
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-actor", ("networks", actorAccess.ObservedNetworks),
                ("paths", actorAccess.CardinalPaths.Count), ("conditional", actorAccess.ConditionalDoorPaths.Count),
                ("reason", actorAccess.Reason)));
            if (actorAccess.EntranceLanes.Count != 0)
            {
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-actor-lanes",
                    ("clear", actorAccess.EntranceLanes.Count(lane => lane.Status == KsProcgenRoomFixtureStatus.Observed)),
                    ("checked", actorAccess.EntranceLanes.Count)));
                foreach (var lane in actorAccess.EntranceLanes.Where(lane => lane.Status != KsProcgenRoomFixtureStatus.Observed).Take(16))
                    shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-actor-lane",
                        ("port", lane.PortId), ("x", lane.Threshold.X), ("y", lane.Threshold.Y), ("reason", lane.Reason)));
            }
            foreach (var door in actorAccess.Doors.Take(16))
                shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-stage-actor-door",
                    ("x", door.Cell.X), ("y", door.Cell.Y), ("reason", door.Result)));
        }
    }

    private void ReportForecast(IConsoleShell shell, KsProcgenPowerScenarioResult? scenario)
    {
        if (scenario == null)
            return;
        var kind = Loc.GetString(scenario.Kind == KsProcgenPowerLoadScenarioKind.Nominal
            ? "cmd-ksprocgen_host_check-power-nominal" : "cmd-ksprocgen_host_check-power-peak");
        if (scenario.InitialCharge is not { } observed || scenario.EmptyStart is not { } empty)
        {
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-power-unavailable", ("kind", kind),
                ("reason", scenario.IssueCode ?? scenario.Status.ToString())));
            return;
        }
        var demand = observed.Deliveries.Count(delivery => delivery.RequiredWatts > 0f);
        if (demand == 0)
        {
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-power-no-demand", ("kind", kind)));
            return;
        }
        shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-power-forecast", ("kind", kind), ("demand", demand),
            ("satisfied", observed.Deliveries.Count(delivery => delivery.RequiredWatts > 0f && delivery.Satisfied)),
            ("empty", empty.Deliveries.Count(delivery => delivery.RequiredWatts > 0f && delivery.Satisfied)),
            ("ticks", scenario.ObservationTicks)));
        if (scenario.IssueCode is { } issue)
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-power-rejected", ("kind", kind), ("reason", issue)));
    }

    private void ReportIssue(IConsoleShell shell, string reason)
    {
        if (reason is "HostRoundTripCancelled" or "HostedPowerTrialCancelled" or "HostedJobRestarted" or "HostedPowerTrialRestarted")
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_host_check-cancelled"));
        else
            shell.WriteError(Loc.GetString("cmd-ksprocgen_host_check-failed", ("reason", reason)));
    }
}
