using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Server.Atmos.Components;
using Content.Server.Power.Components;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Power;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Components;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageSystem
{
    [Dependency] private KsProcgenHostSnapshotSystem _hostSnapshots = default!;
    [Dependency] private KsProcgenAreaSnapshotSystem _hostAreas = default!;
    [Dependency] private KsProcgenLayoutInstantiationSystem _hostLayouts = default!;
    [Dependency] private KsProcgenRoomFixtureSystem _hostFixtures = default!;
    [Dependency] private MapLoaderSystem _hostLoader = default!;

    private static readonly HashSet<string> HostGridComponents = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "MapGrid", "Physics", "Fixtures", "Broadphase", "GridSplitNode", "ChunkContainer",
        "OccluderTree", "LightTree", "SpreaderGrid", "Shuttle", "ImplicitRoof", "GridPathfinding", "Gravity", "TileHistory",
        "GridAtmosphere", "GasTileOverlay", "ExplosionAirtightGrid", "RadiationGridResistance",
    };
    private static readonly HashSet<string> HostMarkerComponents = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "Marker", "Clickable", "InteractionOutline", "Tag", "Sprite",
        "KsProcgenAreaCell", "KsProcgenEntrance",
    };
    private static readonly HashSet<string> HostStructurePrototypes = new(StringComparer.Ordinal)
    {
        "WallSolid", "WallReinforced", "Window", "ReinforcedWindow",
    };
    private static readonly HashSet<string> HostStructureDefaults = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "Physics", "Fixtures", "Clickable", "GravityAffected", "Pullable", "Tag",
        "Stainable", "Anchorable", "Rotatable", "RangedDamageSound", "IsRoof", "Sprite", "Icon",
        "PlacementReplacement", "Damageable", "Injurable", "Airtight", "StaticPrice", "RadiationBlocker",
        "BlockWeather", "SunShadowCast", "Occluder", "KsThermalSource", "KsRadarSource", "Construction",
        "RCDDeconstructable", "Destructible", "IconSmooth", "Appearance", "GenericVisualizer",
        "WallReplacementMarker", "ReinforcedWallReplacementMarker", "DeltaPressure", "MeleeSound",
        "ESInteractionIgnoreAnchoredInTile", "ExaminableDamage", "Repairable", "DamageVisuals", "InteractionPopup",
    };
    private static readonly HashSet<string> HostStructureOverrides = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "Airtight",
    };
    private static readonly HashSet<string> HostCablePrototypes = new(StringComparer.Ordinal)
    {
        "CableHV", "CableMV", "CableApcExtension",
        "CableHVUncuttable", "CableMVUncuttable", "CableApcExtensionUncuttable",
    };
    private static readonly HashSet<string> HostCableDefaults = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "Visibility", "Cable", "Clickable", "InteractionOutline", "Physics",
        "Fixtures", "CollideOnAnchor", "Appearance", "Sprite", "Damageable", "Injurable", "Destructible",
        "SubFloorHide", "Electrified", "CableVis", "RCDDeconstructable", "PlacementReplacement", "Icon",
        "NodeContainer", "CableVisualizer", "AmbientSound", "ArcFlashCable", "PowerProvider", "ExtensionCableProvider",
    };
    private static readonly HashSet<string> HostCableOverrides = new(StringComparer.Ordinal) { "MetaData", "Transform" };
    private static readonly HashSet<string> HostPowerSourcePrototypes = new(StringComparer.Ordinal)
    {
        "GeneratorBasic", "GeneratorBasic15kW", "DebugGenerator",
    };
    private static readonly HashSet<string> HostPowerSourceDefaults = HostStructureDefaults.Concat(
        ["Animateable", "InteractionOutline", "AmbientSound", "NodeContainer", "PowerMonitoringDevice",
            "PowerSupplier", "PacifismDangerousAttack", "Explosive", "Electrified", "GuideHelp"]).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> HostPowerSourceOverrides = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "PowerSupplier",
    };
    [Dependency] private SharedDoorSystem _hostDoors = default!;
    internal static bool IsStandardHostedAirlock(string? prototype) =>
        prototype is "Airlock" or "AirlockGlass" or "AirlockRCDResistant";

    private static readonly HashSet<string> HostAirlockDefaults = HostStructureDefaults.Concat(
        ["StationAiWhitelist", "InteractionOutline", "EmissiveLayers", "DoorPrySound", "AnimationPlayer",
            "LayerChangeOnWeld", "ContainerFill", "AccessReader", "Door", "ContainerContainer", "Weldable", "Airlock",
            "NavMapDoor", "DoorBolt", "WiresVisuals", "ElectrocutionHUDVisuals", "ApcPowerReceiver",
            "ExtensionCableReceiver", "Electrified", "WiresPanel", "WiresPanelSecurity", "Wires", "DoorSignalControl",
            "DeviceNetwork", "WirelessNetworkConnection", "DeviceLinkSink", "DeviceLinkSource", "SoundOnOverload",
            "SpawnOnOverload", "UserInterface", "Paintable", "LightningTarget", "PryUnpowered", "GuideHelp"])
        .ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> HostAirlockOverrides = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "AccessReader", "Airtight", "Door", "DoorBolt", "Occluder", "ContainerContainer", "DeviceNetwork",
    };
    private static readonly HashSet<string> HostDoorBoardDefaults = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "Item", "Animateable", "Clickable", "InteractionOutline", "MovedByPressure",
        "EmitSoundOnCollide", "EmitSoundOnLand", "DamageOnHighSpeedImpact", "CollisionWake", "GravityAffected",
        "Physics", "Fixtures", "Sprite", "Pullable", "DamageExaminable", "EmitSoundOnPickup", "EmitSoundOnDrop",
        "PhysicalComposition", "Circuitboard", "Tag", "DoorElectronics", "AccessReader", "ActivatableUI", "UserInterface",
    };
    private static readonly HashSet<string> HostDoorBoardOverrides = new(StringComparer.Ordinal)
    {
        "MetaData", "Transform", "AccessReader", "Physics", "EmitSoundOnCollide",
    };
    private sealed record HostReplayRow(string PrototypeId, bool MapInitialized);
    private sealed record HostMemberState(EntityUid Parent, Vector2 Position, Angle Rotation, bool Anchored,
        EntityLifeStage LifeStage, string Name, string Description, HostAirtightState? Seal, HostPowerSourceState? Supply, HostDoorState? Door);
    private sealed record HostDoorState(DoorState State, bool ClickOpen, bool Bolted);
    private sealed record HostAirtightState(bool Blocked, AtmosDirection Directions, bool ExcludesAir);
    private sealed record HostPowerSourceState(bool Enabled, float MaximumWatts, float RampRate, float RampTolerance,
        float RampPosition, string? NodeId, Voltage Voltage);

    internal bool TryRoundTripHostedGrid(KsProcgenRequest request, KsProcgenHostSnapshot host, KsProcgenHostGridImage image,
        string hostKey, ulong paintHash,
        out KsProcgenIssue? issue, out KsProcgenHostedStageObservations? observations,
        KsProcgenHostedDraft? draft = null, EntityUid? actorUid = null, CancellationToken cancellationToken = default,
        KsProcgenSourceWorkLedger? nativeWork = null, KsProcgenGeneratedPlanningWork? generatedWork = null,
        KsProcgenHostedPowerTrial? powerTrial = null)
    {
        observations = null;
        if (powerTrial != null && (draft == null || powerTrial.Scene != null ||
            powerTrial.Source != null && draft.Proposal.Electrical == null || !_maps.IsPaused(host.Frame.MapId)))
            return RejectHostRoundTrip("HostedPowerTrialPausedElectricalHostRequired", out issue);
        if (powerTrial != null && nativeWork == null &&
            !KsProcgenSourceWorkLedger.TryCreate(new(), KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage,
                out nativeWork, maximumHostedPowerScenarioWork: KsProcgenPowerScenarioOptions.DefaultMaximumWork))
            return RejectHostRoundTrip("HostedPowerTrialWorkBudgetUnavailable", out issue);

        var allocationLimit = Math.Min(KsProcgenPreviewOperationSystem.MaximumAllocationsPerStage,
            nativeWork?.Remaining(KsProcgenSourceWorkKind.Allocations) ?? int.MaxValue);
        if (image.Members >= allocationLimit || (draft?.Scene.EntityCount ?? 0) >= allocationLimit - image.Members)
            return RejectHostRoundTrip("HostRoundTripMemberBudget", out issue);
        if (PendingCleanupFailure() is { } recovery)
        {
            issue = recovery.Issue;
            return false;
        }
        if (!_hostSnapshots.TryCaptureGridImage(host, out var freshImage, out issue, cancellationToken, nativeWork))
            return false;
        if (!SameSourceImage(image, freshImage!))
            return RejectHostRoundTrip("HostImageSourceDrift", out issue);
        var replayImage = freshImage!;
        KsProcgenPrototypeManifest? definitions = null;
        if (draft != null)
        {
            if (!draft.Host.Matches(host))
                return RejectHostRoundTrip("HostDraftContextDrift", out issue);
            if (CheckTheme() is { } themeIssue)
                return RejectHostRoundTrip(themeIssue, out issue);
            if (draft.ObstructedTiles != 0 || draft.OccupiedAnchorCells != 0)
                return RejectHostRoundTrip("HostRoundTripWriteConflict", out issue);
            var ids = draft.Scene.Entities.Select(entity => entity.PrototypeId).Concat(draft.Scene.Assemblies
                .SelectMany(assembly => assembly.Poses.Members.Select(member => member.Support.EntityPrototypeId))).ToArray();
            if (powerTrial?.Source != null)
                ids = [..ids, KsProcgenRoomFixtureSystem.HostedDoorProbeActor];
            var startupDefinitions = ids.Distinct(StringComparer.Ordinal).SelectMany(HostedStartupPrototypes);
            if (!_prototypeManifestSystem.TryCapture(ids.Concat(startupDefinitions), draft.Scene.Tiles.Select(tile => tile.PrototypeId),
                    out definitions, out issue, cancellationToken: cancellationToken))
                return false;
        }
        if (!_operations.TryEnter(this))
            return RejectHostRoundTrip("OwnedStageOperationActive", out issue);
        _operations.SetSourceWork(this, nativeWork);
        var mapId = MapId.Nullspace;
        var mapUid = EntityUid.Invalid;
        var allocations = new List<EntityUid>();
        var originalByYaml = new Dictionary<int, HostMemberState>();
        KsProcgenHostedPowerScene? powerScene = null;
        HashSet<EntityUid>? poweredLights = null;
        IReadOnlyList<EntityUid>? emittedEntities = null;
        KsProcgenHostedAccessObservation? checkedAccess = null;
        KsProcgenHostedAtmosphereObservation? checkedAtmosphere = null;
        KsProcgenAtmosphereObservationPlan? gasPlan = null;
        KsProcgenHostedElectricalObservation? checkedElectrical = null;
        KsProcgenHostedLightingObservation? checkedLighting = null;
        KsProcgenRoomFixtureReport? checkedActor = null;
        string? failure = "HostRoundTripNativeFailure";
        string? failureDetails = null;
        KsProcgenProvisionalCleanup? pending = null;
        try { failure = Execute(); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { failure = "HostRoundTripCancelled"; }
        catch (Exception exception)
        {
            Log.Debug($"Detached host grid load failed: {exception}");
            failure = "HostRoundTripNativeFailure";
        }
        finally
        {
            _operations.SetCapture(this, null);
            try
            {
                if ((failure != null || powerScene == null) && (mapId != MapId.Nullspace || allocations.Count != 0))
                {
                    powerScene = null;
                    pending = _provisionalCleanup.RecoverFailed(this, mapId, mapUid, allocations, null, request.RequestId);
                }
            }
            finally { _operations.Exit(this); }
        }
        if (pending != null)
            return RejectHostRoundTrip(pending.IssueCode, out issue);
        if (failure != null)
        {
            issue = new(failure, failureDetails ?? "Detached host grid round-trip did not complete.");
            return false;
        }
        var handedOff = false;
        try
        {
            return VerifyResult(out issue, out observations);
        }
        finally
        {
            if (!handedOff && powerScene != null)
                _hostPowerRuns.DiscardPrepared(powerScene);
        }

        bool VerifyResult(out KsProcgenIssue? resultIssue, out KsProcgenHostedStageObservations? resultObservations)
        {
            resultObservations = null;
            var result = InspectSource();
            if (result != null)
            {
                resultIssue = result;
                return false;
            }
            if (draft != null)
            {
                if (checkedAccess == null || checkedAtmosphere == null)
                    return RejectHostRoundTrip("HostStageObservationsIncomplete", out resultIssue);
                if (CheckTheme() is { } themeIssue)
                    return RejectHostRoundTrip(themeIssue, out resultIssue);
                if (!_prototypeManifestSystem.Matches(definitions!, out resultIssue))
                    return false;

                var identity = new KsProcgenHostedStageIdentity(host.Frame, hostKey, paintHash, host.RequestHash,
                    draft.SemanticHash, draft.Scene.AccessTopology!.ConfigurationId, draft.CapturedThemeId!,
                    draft.Proposal.ContentDeclarationHash, replayImage.Sha256, image.StateSha256, image.SourceMembers,
                    definitions!.ContentHash, actorUid, powerTrial?.Source, GasOnly: powerTrial is { Source: null });
                resultObservations = new(identity, checkedAccess, checkedAtmosphere,
                    checkedElectrical == null ? null : checkedElectrical with { Connections = [] }, checkedLighting, checkedActor);
                if (powerScene != null)
                {
                    powerTrial!.Scene = powerScene with
                    {
                        RecheckSource = RecheckHostedOperation,
                        Identity = identity,
                        SourceFrame = host.Frame,
                    };
                    handedOff = true;
                }
            }
            resultIssue = null;
            return true;
        }

        KsProcgenIssue? InspectSource()
        {
            try
            {
                if (CheckLiveHost() is { } drift)
                    return new(drift, "The source frame or paint changed.");
                foreach (var (yaml, uid) in image.SourceMembers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!TryComp(uid, out TransformComponent? transform) || !TryComp(uid, out MetaDataComponent? meta) ||
                        !HasHostedDoorContainment(uid, meta) || MemberState(uid, transform, meta) != originalByYaml[yaml])
                        return new("HostImageSourceDrift", "A captured source member changed.");
                }
                if (!_hostSnapshots.TryCaptureGridImage(host, out var currentImage, out var captureIssue, cancellationToken, nativeWork))
                    return captureIssue;
                return SameSourceImage(image, currentImage!) ? null : new("HostImageSourceDrift", "The source image changed.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return new("HostRoundTripCancelled", "Source verification was cancelled.");
            }
        }

        KsProcgenIssue? RecheckHostedOperation()
        {
            if (!_maps.IsPaused(host.Frame.MapId))
                return new("HostedPowerTrialPausedElectricalHostRequired", "The source map did not stay paused.");
            if (InspectSource() is { } drift)
                return drift;
            if (CheckTheme() is { } themeDrift)
                return new(themeDrift, "The selected theme changed.");
            return _prototypeManifestSystem.Matches(definitions!, out var definitionIssue) ? null : definitionIssue;
        }

        string? CheckTheme()
        {
            if (draft?.CapturedThemeId is not { } id)
                return "HostDraftThemeRequired";
            if (!KsProcgenThemeCatalog.TryCapture(ProtoMan, id, out var current, out var themeIssue))
                return themeIssue?.Code ?? "HostDraftThemeUnavailable";
            return current!.DeclarationHash == draft.Proposal.ContentDeclarationHash ? null : "HostDraftThemeDrift";
        }

        bool MatchesPaint(EntityUid grid)
        {
            var paint = _hostAreas.Snapshot(grid, hostKey);
            return paint.Status is KsProcgenStatus.Success or KsProcgenStatus.NoOp && paint.SnapshotHash == paintHash;
        }

        string? CheckLiveHost()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!MatchesPaint(host.Frame.Grid))
                return "HostDraftPaintDrift";
            if (!_hostSnapshots.TryCapture(host.Frame.Grid, request, out var current, out var captureIssue, cancellationToken))
                return captureIssue!.Code;
            return host.Matches(current!) ? null : "HostDraftContextDrift";
        }

        string? Execute()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_hostSnapshots.TryReadGridImage(host, replayImage, out var document, out var readIssue, cancellationToken, nativeWork))
                return readIssue!.Code;
            if (!TryAdmitHostRows(document!, image.GridYamlId, out var expected, cancellationToken))
                return "HostRoundTripUnsupportedComponent";
            if (CheckLiveHost() is { } drift)
                return drift;
            foreach (var (yaml, uid) in image.SourceMembers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryComp(uid, out TransformComponent? transform) || !TryComp(uid, out MetaDataComponent? meta))
                    return "HostImageSourceDrift";
                if (!HasHostedDoorContainment(uid, meta))
                    return "HostRoundTripDoorContainmentMismatch";
                originalByYaml.Add(yaml, MemberState(uid, transform, meta));
            }

            var hostTerrain = host.Terrain.Keys.ToArray();
            var originalGasIssue = _hostAtmosphere.KsCaptureHostedSavedMixtures(host.Frame.Grid, hostTerrain,
                out var originalGas, cancellationToken);
            if (originalGasIssue != null)
                return originalGasIssue;

            _operations.SetCapture(this, allocations);
            mapUid = _maps.CreateMap(out mapId, runMapInit: false);
            _maps.SetPaused(mapId, true);
            Comp<MapComponent>(mapUid).LightingEnabled = host.Frame.LightingEnabled;
            if (allocations.Count != 1 || allocations[0] != mapUid)
                return "HostRoundTripAllocationMismatch";
            var options = new MapLoadOptions
            {
                MergeMap = mapId,
                ExpectedCategory = FileCategory.Grid,
                DeserializationOptions = new() { StoreYamlUids = true },
            };
            if (!_hostLoader.TryLoadGeneric(document!, "procgen detached host", out var loaded, options))
                return "HostRoundTripNativeLoadRejected";
            cancellationToken.ThrowIfCancellationRequested();
            if (loaded.Grids.Count != 1 || loaded.Maps.Count != 0 || loaded.Entities.Count != image.Members ||
                allocations.Count != image.Members + 1 || !loaded.Entities.SetEquals(allocations.Skip(1)) ||
                !_maps.TryGetMap(mapId, out var registeredRoot) || registeredRoot != mapUid ||
                !_maps.IsPaused(mapId) || _maps.IsInitialized(mapId))
                return "HostRoundTripAllocationMismatch";

            var grid = loaded.Grids.Single();
            var copiedByYaml = new Dictionary<int, EntityUid>();
            var sourceMembers = new Dictionary<EntityUid, HostMemberState>();
            var initialized = 0;
            foreach (var member in loaded.Entities)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryComp(member, out YamlUidComponent? yaml) || !copiedByYaml.TryAdd(yaml.Uid, member) ||
                    !expected.TryGetValue(yaml.Uid, out var row) ||
                    !TryComp(member, out MetaDataComponent? meta) || (meta.EntityPrototype?.ID ?? "") != row.PrototypeId ||
                    !meta.EntityPaused || EntityManager.IsQueuedForDeletion(member) ||
                    meta.EntityLifeStage != (row.MapInitialized ? EntityLifeStage.MapInitialized : EntityLifeStage.Initialized) ||
                    !TryComp(member, out TransformComponent? transform) || transform.MapUid != mapUid ||
                    (member == grid.Owner) != (yaml.Uid == image.GridYamlId))
                    return "HostRoundTripMemberMismatch";
                if (meta.EntityLifeStage == EntityLifeStage.MapInitialized)
                    initialized++;
                if (!HasHostedDoorContainment(member, meta))
                    return "HostRoundTripDoorContainmentMismatch";
                sourceMembers.Add(member, MemberState(member, transform, meta));
            }
            if (initialized != image.InitializedMembers)
                return "HostRoundTripLifecycleMismatch";
            var copiedBySource = image.SourceMembers.ToDictionary(entry => entry.Value, entry => copiedByYaml[entry.Key]);
            foreach (var (yaml, state) in originalByYaml)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var parent = yaml == image.GridYamlId ? mapUid : copiedBySource.GetValueOrDefault(state.Parent);
                var member = copiedByYaml[yaml];
                var expectedState = state with { Parent = parent };
                var copiedState = sourceMembers[member];
                if (copiedState != expectedState &&
                    TryRestoreHostedMarker(grid, mapUid, member, expectedState, copiedState))
                {
                    if (allocations.Count != image.Members + 1 || !TryComp(member, out TransformComponent? rebound) ||
                        rebound.MapUid != mapUid || !TryComp(member, out MetaDataComponent? reboundMeta) ||
                        !reboundMeta.EntityPaused || EntityManager.IsQueuedForDeletion(member))
                        return "HostRoundTripMarkerBindingDrift";
                    copiedState = MemberState(member, rebound, reboundMeta);
                    sourceMembers[member] = copiedState;
                }
                if (!parent.IsValid() || copiedState != expectedState)
                {
                    failureDetails = $"Detached host row {yaml} ({expected[yaml].PrototypeId}) expected {expectedState}, observed {copiedState}.";
                    return "HostRoundTripMemberStateMismatch";
                }
            }
            var loadedGasIssue = _hostAtmosphere.KsCaptureHostedSavedMixtures(grid.Owner, hostTerrain,
                out var loadedGas, cancellationToken);
            if (loadedGasIssue != null)
                return loadedGasIssue;
            if (loadedGas.Count != originalGas.Count ||
                originalGas.Any(entry => !loadedGas.TryGetValue(entry.Key, out var mixture) || !entry.Value.Matches(mixture)))
                return "HostedGasReplayMismatch";
            if (!MatchesPaint(grid.Owner))
                return "HostRoundTripPaintMismatch";
            if (!_hostSnapshots.TryCapture(grid.Owner, request, out var cloned, out var clonedIssue, cancellationToken))
                return clonedIssue!.Code;
            if (!host.Matches(cloned! with { Frame = host.Frame }))
                return "HostRoundTripGeometryMismatch";
            if (draft == null)
                return null;
            if (PlaceDraft(grid, cloned!, out var initializedMap) is { } draftIssue)
                return draftIssue;
            foreach (var (member, state) in sourceMembers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryComp(member, out TransformComponent? transform) || transform.MapUid != mapUid ||
                    !TryComp(member, out MetaDataComponent? meta) || !meta.EntityPaused ||
                    EntityManager.IsQueuedForDeletion(member) || !HasHostedDoorContainment(member, meta) ||
                    MemberState(member, transform, meta) !=
                    (initializedMap ? state with { LifeStage = EntityLifeStage.MapInitialized } : state))
                    return "HostRoundTripProtectedMemberDrift";
            }
            if (!KsProcgenGeometry.TryNormalize(request, out var shape, out var shapeIssue))
                return shapeIssue!.Code;
            var readback = originalGas.Keys.Where(cell => !shape!.CanWrite(cell)).ToArray();
            var finalGasIssue = _hostAtmosphere.KsCaptureHostedSavedMixtures(grid.Owner, readback,
                out var finalGas, cancellationToken);
            if (finalGasIssue != null)
                return finalGasIssue;
            if (finalGas.Count != readback.Length || readback.Any(cell =>
                    !finalGas.TryGetValue(cell, out var mixture) || !originalGas[cell].Matches(mixture)))
                return "HostedProtectedGasDrift";
            if (!TryAuditHostedAccess(grid.Owner, request, draft, allocations, out checkedAccess, out var accessIssue, cancellationToken,
                    nativeWork))
                return accessIssue!.Code;
            if (powerTrial == null)
                return null;
            if (powerTrial.Source == null)
                return PrepareHostedPowerScene(grid.Owner, mapId, mapUid, request.RequestId, allocations,
                    null, draft, [], null, null, gasPlan, nativeWork, cancellationToken, out powerScene);
            if (checkedElectrical?.IssueCode is { } electricalIssue)
                return electricalIssue;
            if (!initializedMap || checkedElectrical is not { Connections.Count: > 0 } electrical)
                return "HostedPowerTrialBindingsUnavailable";
            if (!copiedBySource.TryGetValue(powerTrial.Source.Value, out var source))
                return "HostedPowerTrialSourceNotInCapturedGrid";
            if (PrepareHostedDoorPlan(grid.Owner, draft, shape!, emittedEntities!, allocations, allocationLimit,
                    out var doorPlan) is { } doorIssue)
                return doorIssue;
            return PrepareHostedPowerScene(grid.Owner, mapId, mapUid, request.RequestId, allocations,
                source, draft, electrical.Connections, poweredLights, doorPlan, gasPlan, nativeWork, cancellationToken, out powerScene);
        }

        string? PlaceDraft(Entity<MapGridComponent> grid, KsProcgenHostSnapshot cloned, out bool initializedMap)
        {
            initializedMap = false;
            var before = allocations.Count;
            grid.Comp.CanSplit = false;
            var placement = PlaceScene(draft!.Scene, definitions!, draft.Proposal, grid, allocations,
                allocationLimit, out var entities, out var assemblies,
                cancellationToken, preserveMatchingTiles: true);
            if (placement != null)
                return placement.Issue!.Code;
            emittedEntities = entities;
            var expected = entities.Concat(assemblies.SelectMany(assembly => assembly.Values)).ToHashSet();
            if (expected.Count != draft.Scene.EntityCount || !expected.SetEquals(allocations.Skip(before)) ||
                allocations.Count != before + expected.Count)
                return "HostRoundTripAllocationMismatch";
            if (CheckPlacement(initialized: false) is { } beforeIssue)
                return beforeIssue;
            var expectedCount = allocations.Count;
            var transform = Transform(grid.Owner);
            var position = transform.LocalPosition;
            var rotation = transform.LocalRotation;
            bool OwnsInitializedFrame() => allocations.Count == expectedCount && OwnsFrameAtMost(expectedCount);
            bool OwnsFrameAtMost(int maximum) => _operations.IsCapturing(allocations) && allocations.Count <= maximum &&
                _maps.TryGetMap(mapId, out var actualMap) && actualMap == mapUid && _maps.IsPaused(mapId) &&
                _maps.IsInitialized(mapId) && TryComp(grid.Owner, out MapGridComponent? currentGrid) &&
                ReferenceEquals(currentGrid, grid.Comp) && !currentGrid.CanSplit &&
                TryComp(grid.Owner, out TransformComponent? currentTransform) && currentTransform.ParentUid == mapUid &&
                currentTransform.MapUid == mapUid && currentTransform.LocalPosition == position && currentTransform.LocalRotation == rotation;
            string? InitializePrivateMap()
            {
                cancellationToken.ThrowIfCancellationRequested();
                var membersIssue = _ownership.InspectMapMembers(mapUid, allocations, expectedCount, "HostedStage",
                    out var orderedMembers, out _);
                if (membersIssue != null || orderedMembers.Count != expectedCount)
                    return membersIssue ?? "HostRoundTripAllocationMismatch";
                var originalCount = expectedCount;
                if (!TryCaptureHostedStartupFills(orderedMembers, definitions!, out var fills, out var fillCount, allocationLimit, cancellationToken))
                    return "HostedStageStartupFillUnsupported";
                expectedCount += fillCount;
                _maps.InitializeMap(mapId, unpause: false);
                // Recursive map initialization skips an already initialized parent and its subtree.
                // The native image can contain such a parent with newly generated children.
                foreach (var uid in orderedMembers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!OwnsFrameAtMost(expectedCount))
                    {
                        var native = CompOrNull<TransformComponent>(grid.Owner);
                        var spawned = allocations.Skip(originalCount).Take(16)
                            .Select(entity => CompOrNull<MetaDataComponent>(entity)?.EntityPrototype?.ID ?? "<unprototyped>");
                        failureDetails = $"Expected at most {expectedCount} members, observed {allocations.Count} ({string.Join(", ", spawned)} added). " +
                            $"Map paused: {_maps.IsPaused(mapId)}. Initialized: {_maps.IsInitialized(mapId)}. " +
                            $"Grid can split: {grid.Comp.CanSplit}. Current grid pose: {native?.LocalPosition}, {native?.LocalRotation}.";
                        return "HostedStageStartupFrameDrift";
                    }
                    if (!TryComp(uid, out MetaDataComponent? meta) || !meta.EntityPaused ||
                        EntityManager.IsQueuedForDeletion(uid) ||
                        uid != mapUid && (!TryComp(uid, out TransformComponent? memberTransform) || memberTransform.MapUid != mapUid))
                    {
                        failureDetails = $"Member {uid} ({meta?.EntityPrototype?.ID}) did not remain paused in the detached map.";
                        return "HostedStageStartupMemberDrift";
                    }
                    if (meta.EntityLifeStage == EntityLifeStage.Initialized)
                        EntityManager.RunMapInit(uid, meta);
                    else if (meta.EntityLifeStage != EntityLifeStage.MapInitialized)
                        return "HostedStageStartupMemberDrift";
                }
                if (!MatchesHostedStartupFills(allocations, originalCount, fills, cancellationToken))
                    return "HostedStageStartupFillDrift";
                return OwnsInitializedFrame() ? CheckPlacement(initialized: true) : "HostedStageStartupFrameDrift";
            }
            checkedAtmosphere = AuditHostedAtmosphere(grid.Owner, request, draft, InitializePrivateMap, OwnsInitializedFrame,
                out var startupFailure, cancellationToken, powerTrial == null ? null : mapUid, nativeWork, out gasPlan);
            if (startupFailure != null)
                return startupFailure;
            if (draft.Proposal.Electrical is { } electrical)
            {
                if (!_maps.IsInitialized(mapId) && InitializePrivateMap() is { } electricalStartupIssue)
                    return electricalStartupIssue;
                checkedElectrical = _ownedElectrical.InspectHostedTopology(grid.Owner, allocations, draft.Scene, electrical,
                    entities, assemblies, OwnsInitializedFrame, generatedWork?.RemainingElectricalWork ??
                    new KsProcgenOwnedStageBudgets().MaximumElectricalWork, cancellationToken, nativeWork);
                generatedWork?.SpendElectrical(checkedElectrical.Work);
            }
            if (draft.Proposal.Lighting!.Regions.Any(region => region.Proposal.Status != KsProcgenLightingPlanStatus.NotRequested))
            {
                if (powerTrial?.Source != null)
                {
                    poweredLights = new();
                    for (var index = 0; index < draft.Scene.Entities.Count; index++)
                        if (draft.Scene.Entities[index].Kind == KsProcgenOwnedSceneEntityKind.Light &&
                            HasComp<ApcPowerReceiverComponent>(entities[index]))
                            poweredLights.Add(entities[index]);
                }

                if (host.Frame.LightingEnabled && _hostLightTree.IsAvailable && !_maps.IsInitialized(mapId) &&
                    InitializePrivateMap() is { } lightingStartupIssue)
                    return lightingStartupIssue;
                checkedLighting = AuditHostedLighting(grid.Owner, mapUid, allocations, draft, nativeWork, cancellationToken);
            }
            if (actorUid != null && !_maps.IsInitialized(mapId) && InitializePrivateMap() is { } accessStartupIssue)
                return accessStartupIssue;
            initializedMap = _maps.IsInitialized(mapId);
            if (initializedMap)
            {
                if (!OwnsInitializedFrame())
                    return "HostedStageStartupFrameDrift";
                if (CheckPlacement(initialized: true) is { } finalIssue)
                    return finalIssue;
            }
            if (actorUid is { } actor)
            {
                checkedActor = _hostFixtures.InspectHostedActor(grid.Owner, mapUid, actor, allocations, draft,
                    request, entities, cancellationToken, HostedActorBudgets(nativeWork));
                if (nativeWork != null)
                {
                    nativeWork.ChargeExecuted(KsProcgenSourceWorkKind.SceneScans, checkedActor.ScannedEntities);
                    nativeWork.ChargeExecuted(KsProcgenSourceWorkKind.FixturePairs, checkedActor.FixturePairs);
                    nativeWork.ChargeExecuted(KsProcgenSourceWorkKind.NativeExpandedCells, checkedActor.ExpandedCells);
                    nativeWork.ChargeExecuted(KsProcgenSourceWorkKind.FloorProbes, checkedActor.FloorProbes);
                    nativeWork.ChargeExecuted(KsProcgenSourceWorkKind.WitnessSteps, checkedActor.WitnessSteps);
                }
            }
            return null;

            string? CheckPlacement(bool initialized)
            {
                var membersIssue = _ownership.InspectMapMembers(mapUid, allocations, allocations.Count, "HostedStage",
                    out var currentMembers, out _);
                if (membersIssue != null || currentMembers.Count != allocations.Count)
                    return membersIssue ?? "HostRoundTripAllocationMismatch";
                if (initialized && currentMembers.Any(uid => !TryComp(uid, out MetaDataComponent? meta) ||
                        !meta.EntityPaused || meta.EntityLifeStage != EntityLifeStage.MapInitialized || EntityManager.IsQueuedForDeletion(uid)))
                    return "HostedStageStartupMemberDrift";
                if (!_prototypeManifestSystem.Matches(definitions!, out var definitionIssue))
                    return definitionIssue!.Code;
                if (InspectSceneMembers(draft.Scene, definitions!, grid.Owner, entities, assemblies, initialized) is { } placementIssue)
                    return placementIssue;
                var boundary = draft.Proposal.Structure!.SourceHull!.Boundary!;
                var requiredCorners = boundary.CornerEnvelopeOwners.Keys.Concat(boundary.UnresolvedCorners);
                if (_hostLayouts.InspectHullCorners(grid, [], allocations, null, cancellationToken,
                        requiredCorners: requiredCorners) is { } hullIssue)
                    return hullIssue;
                if (!MatchesPaint(grid.Owner))
                    return "HostRoundTripPaintMismatch";
                var addedTiles = draft.Scene.Tiles.Count(tile => !cloned.Terrain.ContainsKey(tile.Cell));
                if (_maps.GetFilledTileCount(grid) != cloned.Terrain.Count + addedTiles)
                    return "HostRoundTripTerrainDrift";
                foreach (var intent in draft.Scene.Tiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var expectedTile = cloned.Terrain.GetValueOrDefault(intent.Cell, new Tile(intent.TileId));
                    if (_maps.GetTileRef(grid.Owner, grid.Comp, intent.Cell).Tile != expectedTile)
                        return "HostRoundTripTerrainDrift";
                }
                foreach (var (cell, tile) in cloned.Terrain)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (_maps.GetTileRef(grid.Owner, grid.Comp, cell).Tile != tile)
                        return "HostRoundTripTerrainDrift";
                }
                return null;
            }
        }
    }

    private static KsProcgenSourceConnectivityBudgets? HostedActorBudgets(KsProcgenSourceWorkLedger? work) =>
        work == null ? null : new()
        {
            MaximumScannedEntities = work.Remaining(KsProcgenSourceWorkKind.SceneScans),
            MaximumFixturePairs = work.Remaining(KsProcgenSourceWorkKind.FixturePairs),
            MaximumExpandedCells = work.Remaining(KsProcgenSourceWorkKind.NativeExpandedCells),
            MaximumFloorProbes = work.Remaining(KsProcgenSourceWorkKind.FloorProbes),
            MaximumWitnessSteps = work.Remaining(KsProcgenSourceWorkKind.WitnessSteps),
        };

    private bool TryRestoreHostedMarker(Entity<MapGridComponent> grid, EntityUid map, EntityUid member,
        HostMemberState expected, HostMemberState observed)
    {
        // Native load may move unanchored metadata above empty cells to the map root.
        // Restore only the authored unit-grid binding, once the saved world pose is confirmed.
        if (expected.Parent != grid.Owner || observed.Parent != map || expected.Anchored ||
            (!HasComp<KsProcgenAreaCellComponent>(member) && !HasComp<KsProcgenEntranceComponent>(member)) ||
            observed != (expected with { Parent = map, Position = observed.Position, Rotation = observed.Rotation }))
            return false;
        var cell = new Vector2i((int) MathF.Floor(expected.Position.X), (int) MathF.Floor(expected.Position.Y));
        if (expected.Position != Center(cell) || !_maps.GetTileRef(grid.Owner, grid.Comp, cell).Tile.IsEmpty)
            return false;
        var coordinates = new EntityCoordinates(grid.Owner, expected.Position);
        var actual = _transforms.ToMapCoordinates(new EntityCoordinates(map, observed.Position)).Position;
        var target = _transforms.ToMapCoordinates(coordinates).Position;
        var gridRotation = _transforms.GetWorldRotation(Transform(grid.Owner));
        var mapRotation = _transforms.GetWorldRotation(Transform(map));
        if (Vector2.DistanceSquared(actual, target) > 0.000001f ||
            Math.Abs(Angle.ShortestDistance(mapRotation + observed.Rotation, gridRotation + expected.Rotation).Theta) > 0.000001)
            return false;
        if (_hostAreas.BindMarkerToGrid(grid.Owner, member, cell) != null)
            return false;
        _transforms.SetLocalRotation(member, expected.Rotation);
        return true;
    }

    private HostMemberState MemberState(EntityUid uid, TransformComponent transform, MetaDataComponent meta) =>
        new(transform.ParentUid, transform.LocalPosition, transform.LocalRotation, transform.Anchored,
            meta.EntityLifeStage, meta.EntityName, meta.EntityDescription,
            TryComp(uid, out AirtightComponent? seal) ? new(seal.AirBlocked, seal.AirBlockedDirection, seal.NoAirWhenFullyAirBlocked) : null,
            TryComp(uid, out PowerSupplierComponent? supply) ? new(supply.Enabled, supply.MaxSupply, supply.SupplyRampRate,
                supply.SupplyRampTolerance, supply.SupplyRampPosition, supply.NodeId, supply.Voltage) : null,
            TryComp(uid, out DoorComponent? door) ? new(door.State, door.ClickOpen, _hostDoors.IsBolted(uid)) : null);

    private bool HasHostedDoorContainment(EntityUid uid, MetaDataComponent metadata)
    {
        var id = metadata.EntityPrototype?.ID;
        if (IsStandardHostedAirlock(id))
            return _hostContainers.TryGetContainer(uid, "board", out var container) &&
                container.ContainedEntities.Count == 1 &&
                MetaData(container.ContainedEntities[0]).EntityPrototype?.ID == "DoorElectronics";
        return id != "DoorElectronics" || _hostContainers.TryGetContainingContainer(uid, out var owner) &&
            owner.ID == "board" && IsStandardHostedAirlock(MetaData(owner.Owner).EntityPrototype?.ID);
    }

    private static bool SameSourceImage(KsProcgenHostGridImage expected, KsProcgenHostGridImage current) =>
        current.Frame == expected.Frame && current.StateSha256 == expected.StateSha256 &&
        current.SourceMembers.Count == expected.SourceMembers.Count &&
        expected.SourceMembers.All(entry => current.SourceMembers.TryGetValue(entry.Key, out var uid) && uid == entry.Value);

    private bool TryAdmitHostRows(MappingDataNode document, int gridId, out Dictionary<int, HostReplayRow> expected,
        CancellationToken cancellationToken)
    {
        expected = new();
        foreach (var entry in (SequenceDataNode) document["entities"])
        {
            cancellationToken.ThrowIfCancellationRequested();
            var group = (MappingDataNode) entry;
            if (!group.TryGet<ValueDataNode>("proto", out var name))
                return false;
            var structure = HostStructurePrototypes.Contains(name.Value);
            var cable = HostCablePrototypes.Contains(name.Value);
            var powerSource = HostPowerSourcePrototypes.Contains(name.Value);
            var airlock = IsStandardHostedAirlock(name.Value);
            var board = name.Value == "DoorElectronics";
            if (name.Value != "")
            {
                if (!ProtoMan.TryIndex<EntityPrototype>(name.Value, out var prototype))
                    return false;
                var defaults = structure ? HostStructureDefaults : cable ? HostCableDefaults :
                    powerSource ? HostPowerSourceDefaults : airlock ? HostAirlockDefaults :
                    board ? HostDoorBoardDefaults : HostMarkerComponents;
                if (prototype.Components.Keys.Any(component => !defaults.Contains(component)) ||
                    (structure && !prototype.Components.ContainsKey("Airtight")) ||
                    (cable && !(prototype.Components.ContainsKey("Cable") && prototype.Components.ContainsKey("NodeContainer"))) ||
                    (powerSource && !(prototype.Components.ContainsKey("PowerSupplier") && prototype.Components.ContainsKey("NodeContainer"))) ||
                    (!structure && !cable && !powerSource && !airlock && !board &&
                        !(prototype.Components.ContainsKey("KsProcgenAreaCell") || prototype.Components.ContainsKey("KsProcgenEntrance"))))
                    return false;
            }
            foreach (var value in (SequenceDataNode) group["entities"])
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = (MappingDataNode) value;
                var uid = int.Parse(((ValueDataNode) row["uid"]).Value, CultureInfo.InvariantCulture);
                if ((uid == gridId) != (name.Value == "") || row.Has("missingComponents"))
                    return false;
                var allowed = uid == gridId ? HostGridComponents :
                    structure ? HostStructureOverrides : cable ? HostCableOverrides :
                    powerSource ? HostPowerSourceOverrides : airlock ? HostAirlockOverrides :
                    board ? HostDoorBoardOverrides : HostMarkerComponents;
                if (row.TryGet<SequenceDataNode>("components", out var components))
                {
                    MappingDataNode? lightTree = null;
                    foreach (var node in components)
                    {
                        if (node is not MappingDataNode component || !component.TryGet<ValueDataNode>("type", out var type) ||
                            !allowed.Contains(type.Value))
                            return false;
                        if (type.Value == "LightTree")
                        {
                            if (lightTree != null || component.Children.Count != 1)
                                return false;
                            lightTree = component;
                        }
                        if (type.Value == "DeviceNetwork")
                        {
                            if (component.Children.Keys.Any(field => field is not ("type" or "address" or "receiveFrequency")))
                                return false;
                            // Initialized source doors skip network registration on replay. Native shutdown
                            // removes by address, so a detached door must never retain the source address.
                            component.Remove("address");
                        }
                    }
                    // The native grid initialization creates a fresh tree when enabled.
                    if (lightTree != null)
                        components.Remove(lightTree);
                }
                else if (row.Has("components"))
                    return false;
                var mapInitialized = false;
                if (row.Has("mapInit") && (!row.TryGet<ValueDataNode>("mapInit", out var flag) ||
                    !bool.TryParse(flag.Value, out mapInitialized)))
                    return false;
                if ((airlock || board) && !mapInitialized)
                    return false;
                expected.Add(uid, new(name.Value, mapInitialized));
            }
        }
        return true;
    }

    private static bool RejectHostRoundTrip(string code, out KsProcgenIssue? issue)
    {
        issue = new(code, "Detached host grid round-trip did not complete.");
        return false;
    }
}
