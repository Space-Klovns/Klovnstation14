using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Tag;
using Content.Shared.Wall;
using Content.Server.Power.Components;
using Content.Server.Power.Nodes;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHybridElectricalPreparation(KsProcgenElectricalPlanningContext Context, KsProcgenPrototypeManifest Prototypes);
internal sealed record KsProcgenHybridElectricalPlacement(KsProcgenElectricalPlan Plan, KsProcgenOwnedScene Scene,
    IReadOnlyList<EntityUid> Entities, IReadOnlyList<IReadOnlyDictionary<string, EntityUid>> Assemblies,
    IReadOnlyList<KsProcgenElectricalSourceBinding> Sources, IReadOnlyList<EntityUid> NewCables,
    KsProcgenPrototypeManifest Prototypes);

/// <summary>One shared electrical layout, including native facts from copied room instances.</summary>
public sealed partial class KsProcgenHybridElectricalSystem : EntitySystem
{
    private static readonly ProtoId<TagPrototype> WallTag = "Wall";
    private static readonly ProtoId<TagPrototype> WindowTag = "Window";
    [Dependency] private KsProcgenPlanningSystem _planning = default!;
    [Dependency] private KsProcgenPrototypeManifestSystem _prototypes = default!;
    [Dependency] private SharedTransformSystem _transforms = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private KsProcgenRoomTerrainSystem _terrain = default!;

    internal bool Prepare(KsProcgenProjectArea area, KsProcgenRoomEntityExtraction extraction,
        out KsProcgenHybridElectricalPreparation? preparation, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        preparation = null;
        if (cancellationToken.IsCancellationRequested)
        { issue = new("HybridStageCancelled", "Hybrid electrical preparation was cancelled."); return false; }
        var editable = area.Request.CopyRequest();
        if (!KsProcgenElectricalProfiles.TryResolveSelection(ProtoMan, editable.ElectricalProfile, editable.Electrical,
                area.Content.Theme.Electrical, out var profile, out issue)) return false;
        if (profile == null || profile.Mode == KsProcgenElectricalMode.Disabled) return true;
        var sourceIds = extraction.Rooms.SelectMany(room => room.Entities).Select(entity => entity.PrototypeId)
            .Where(id => id.Length != 0).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (!_planning.TryCaptureElectricalContext(area.Content, profile, out var context, out var manifest, out issue,
                utilityContent: area.UtilityContent, additionalEntities: sourceIds, capturedDefinitions: extraction.Definitions,
                cancellationToken: cancellationToken)) return false;
        preparation = new(context!, manifest!); return true;
    }

    internal bool Place(KsProcgenHybridElectricalPreparation preparation, KsProcgenProjectArea area,
        KsProcgenRequestSnapshot request, KsProcgenInstantiatedLayout source,
        IReadOnlyList<KsProcgenOwnedStageSystem.PlacedScene> generated, EntityUid gridUid, List<EntityUid> allocations,
        int maximumAllocations, KsProcgenGeneratedPlanningWork work, out KsProcgenHybridElectricalPlacement? placed,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        placed = null; issue = null;
        if (!_terrain.CheckContext(gridUid, allocations, maximumAllocations, out issue)) return false;
        var originalMapUid = Transform(gridUid).MapUid; var originalMapId = Transform(gridUid).MapID;
        var originalParent = Transform(gridUid).ParentUid; var originalPosition = Transform(gridUid).LocalPosition;
        var originalRotation = Transform(gridUid).LocalRotation;
        bool FrameMatches()
        {
            if (!_terrain.CheckContext(gridUid, allocations, maximumAllocations, out _)) return false;
            var transform = Transform(gridUid);
            return transform.MapUid == originalMapUid && transform.MapID == originalMapId && transform.ParentUid == originalParent &&
                transform.LocalPosition == originalPosition && transform.LocalRotation == originalRotation;
        }
        var intents = new List<KsProcgenOwnedSceneEntity>(); var entities = new List<EntityUid>();
        var assemblies = new List<KsProcgenOwnedSceneAssembly>(); var assemblyMembers = new List<IReadOnlyDictionary<string, EntityUid>>();
        var regions = new List<KsProcgenThemedRegion>(); var doors = new List<KsProcgenPartitionDoor>();
        var devices = new List<KsProcgenElectricalDevicePlacement>(); var consumers = new List<KsProcgenElectricalPlacement>();
        var cables = new List<KsProcgenElectricalCable>(); var sources = new List<KsProcgenElectricalSourceBinding>();
        var facts = new Dictionary<string, KsProcgenElectricalPrototypeFact>(StringComparer.Ordinal);
        var blocked = new HashSet<Vector2i>(); var floor = new HashSet<Vector2i>();
        var tiles = new Dictionary<Vector2i, KsProcgenOwnedSceneTile>();
        var tileNames = source.Rooms.SelectMany(room => room.Instance.Terrain.Definitions.Bodies)
            .Where(body => body.Kind == KsProcgenPrototypeBodyKind.Tile).GroupBy(body => body.RuntimeTileId)
            .ToDictionary(group => (int) group.Key, group => group.OrderBy(body => body.PrototypeId, StringComparer.Ordinal).First().PrototypeId);
        bool Spend() => work.SpendElectrical();
        string? failure = null;
        bool AddSource(KsProcgenSelectedRoomInstance room)
        {
            var regionId = "Source/" + room.OwnerId;
            var roomCells = room.Instance.Terrain.Tiles.Select(tile => tile.Cell).ToHashSet();
            var walls = new HashSet<Vector2i>();
            foreach (var tile in room.Instance.Terrain.Tiles)
            {
                if (!Spend()) { failure = "HybridElectricalWorkBudget"; return false; }
                if (!tiles.TryAdd(tile.Cell, new(tile.Cell, checked((ushort) tile.Tile.TypeId), tileNames[tile.Tile.TypeId])))
                { failure = "HybridElectricalTerrainOverlap"; return false; }
            }
            foreach (var (yamlUid, uid) in room.Instance.Members.OrderBy(pair => pair.Key))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Spend()) { failure = "HybridElectricalWorkBudget"; return false; }
                var transform = Transform(uid); var metadata = MetaData(uid); var prototypeId = metadata.EntityPrototype?.ID ?? "";
                var pose = _transforms.GetRelativePositionRotation(transform, gridUid); var cell = Cell(pose.Position);
                TryComp(uid, out ApcPowerReceiverComponent? power); TryComp(uid, out ExtensionCableReceiverComponent? receiver);
                TryComp(uid, out CableComponent? cable); TryComp<NodeContainerComponent>(uid, out var nodes);
                bool Has(NodeGroupID group) => nodes?.Nodes.Values.Any(node => node is CableDeviceNode { Enabled: true } && node.NodeGroupID == group) == true;
                var converter = HasComp<BatteryComponent>(uid) && HasComp<PowerNetworkBatteryComponent>(uid) && HasComp<BatteryChargerComponent>(uid);
                bool? substation = converter && HasComp<BatteryDischargerComponent>(uid) && Has(NodeGroupID.HVPower) && Has(NodeGroupID.MVPower) ? true :
                    converter && HasComp<ApcComponent>(uid) && HasComp<ApcPowerProviderComponent>(uid) && Has(NodeGroupID.MVPower) && Has(NodeGroupID.Apc) ? false : null;
                if (prototypeId.Length == 0 && (power != null || cable != null || substation != null))
                { failure = "HybridAnonymousElectricalEntityUnsupported"; return false; }
                var wall = _tags.HasTag(uid, WallTag); var window = _tags.HasTag(uid, WindowTag); var door = HasComp<DoorComponent>(uid);
                var fact = new KsProcgenElectricalPrototypeFact(prototypeId, transform.Anchored, transform.NoLocalRotation,
                    power != null, receiver != null, receiver?.ReceptionRange ?? 0, power?.Load, WallMounted: HasComp<WallMountComponent>(uid), ReceiverConnectable: receiver?.Connectable ?? true);
                var id = regionId + "/" + yamlUid.ToString(CultureInfo.InvariantCulture);
                var voltage = cable == null ? (KsProcgenElectricalVoltage?) null : cable.CableType == CableType.HighVoltage
                    ? KsProcgenElectricalVoltage.High : cable.CableType == CableType.MediumVoltage ? KsProcgenElectricalVoltage.Medium : KsProcgenElectricalVoltage.Low;
                sources.Add(new(id, uid, prototypeId, pose.Position, pose.Rotation, transform.ParentUid, transform.Anchored,
                    substation, voltage, wall, window, door, fact));
                var turns = Enumerable.Range(0, 4).Where(turn => Math.Abs(Angle.ShortestDistance(pose.Rotation, KsProcgenRotation.ToEngineAngle(turn)).Theta) < 0.00001).ToArray();
                var kind = wall ? KsProcgenOwnedSceneEntityKind.Wall : window ? KsProcgenOwnedSceneEntityKind.Window :
                    door ? KsProcgenOwnedSceneEntityKind.Door : cable != null ? KsProcgenOwnedSceneEntityKind.Cable : KsProcgenOwnedSceneEntityKind.Furnishing;
                intents.Add(new(prototypeId, pose.Position, turns.FirstOrDefault(), kind) { Voltage = voltage }); entities.Add(uid);
                if (wall || window) { walls.Add(cell); blocked.Add(cell); }
                if (cable != null) cables.Add(new(prototypeId, cell, voltage!.Value));
                else if (substation is { } role)
                {
                    if (turns.Length != 1) { failure = "HybridElectricalConverterRotationUnsupported"; return false; }
                    devices.Add(new(id, regionId, prototypeId, cell, turns[0], role, fact.WallMounted));
                }
                else if (prototypeId.Length != 0)
                {
                    consumers.Add(new(id, regionId, prototypeId, pose.Position,
                        fact.WallMounted ? KsProcgenPlacementLayer.Wall : transform.ParentUid == gridUid ? KsProcgenPlacementLayer.Floor : KsProcgenPlacementLayer.Surface));
                    facts.Add(id, fact);
                }
            }
            if (!KsProcgenThemeSelector.TrySelect(area.Content, request.Seed, regionId, out var theme, out var themeIssue))
            { failure = themeIssue!.Code; return false; }
            KsProcgenUtilityRoomReservation? closet = null;
            if (devices.Any(device => device.RegionId == regionId && device.Substation) && preparation.Context.Profile.Distribution is { } distribution)
            {
                var interior = roomCells.Except(walls).Except(room.Ports.Select(port => port.Threshold)).ToArray();
                if (room.Ports.Count != 1 || interior.Length == 0) { failure = "HybridSourceSubstationClosetRequired"; return false; }
                var minimum = new Vector2i(interior.Min(cell => cell.X), interior.Min(cell => cell.Y));
                var size = new Vector2i(interior.Max(cell => cell.X) - minimum.X + 1, interior.Max(cell => cell.Y) - minimum.Y + 1);
                var port = room.Ports[0];
                if (!distribution.ClosetInteriorSizes.Any(allowed => allowed == size || new Vector2i(allowed.Y, allowed.X) == size) ||
                    !KsProcgenUtilityRoomReservation.TryCaptureExisting(distribution.ClosetTheme, minimum, size, port.Threshold,
                        port.InsideApproach, port.OutsideApproach, out closet) || !closet!.InteriorCells.ToHashSet().SetEquals(interior) ||
                    !closet.EnclosureCells.Where(cell => cell != port.Threshold).All(walls.Contains))
                { failure = "HybridSourceSubstationClosetRequired"; return false; }
            }
            var protectedCells = room.Ports.SelectMany(port => new[] { port.Threshold, port.InsideApproach, port.OutsideApproach }).ToArray();
            regions.Add(new(regionId, KsProcgenZoneKind.RoomProposal, new[] { regionId }, roomCells.ToArray(), walls.ToArray(), theme!, [])
                { ProtectedPassageCells = protectedCells, UtilityRoom = closet });
            foreach (var port in room.Ports) doors.Add(new(regionId, "", port.Threshold, port.InsideApproach, port.OutsideApproach));
            floor.UnionWith(roomCells.Except(walls)); return true;
        }
        foreach (var room in source.Rooms) if (!AddSource(room)) { issue = new(failure!, "Copied electrical context could not be captured."); return false; }
        for (var index = 0; index < generated.Count; index++)
        {
            var part = generated[index]; var prefix = "Generated/" + index.ToString(CultureInfo.InvariantCulture) + "/";
            foreach (var tile in part.Scene.Tiles) if (!tiles.TryAdd(tile.Cell, tile)) { issue = new("HybridElectricalTerrainOverlap", "Electrical scene claims overlap."); return false; }
            blocked.UnionWith(part.Scene.Blocked); floor.UnionWith(part.Scene.Floor);
            regions.AddRange(part.Proposal.Themes!.Regions.Select(region => region with { Id = prefix + region.Id }));
            doors.AddRange(part.Scene.ElectricalLayout?.Doors ?? []);
            for (var entityIndex = 0; entityIndex < part.Scene.Entities.Count; entityIndex++)
            {
                if (!Spend()) { issue = new("HybridElectricalWorkBudget", "Electrical capture exhausted its allowance."); return false; }
                var intent = part.Scene.Entities[entityIndex]; intents.Add(intent with { ElectricalMemberId = intent.ElectricalMemberId == null ? null : prefix + intent.ElectricalMemberId });
                entities.Add(part.Entities[entityIndex]);
                if (intent.ElectricalMemberId != null)
                {
                    var owner = part.Proposal.Themes.Regions.OrderByDescending(region => region.Id.Length)
                        .FirstOrDefault(region => intent.ElectricalMemberId.StartsWith(region.Id + "/", StringComparison.Ordinal));
                    if (owner == null) { issue = new("HybridElectricalGeneratedBindingInvalid", "A generated electrical binding has no owning region."); return false; }
                    consumers.Add(new(prefix + intent.ElectricalMemberId, prefix + owner.Id, intent.PrototypeId, intent.Position, KsProcgenPlacementLayer.Floor));
                }
            }
            for (var assemblyIndex = 0; assemblyIndex < part.Scene.Assemblies.Count; assemblyIndex++)
            {
                var assembly = part.Scene.Assemblies[assemblyIndex]; var regionId = prefix + assembly.RegionId;
                assemblies.Add(assembly with { RegionId = regionId }); assemblyMembers.Add(part.Assemblies[assemblyIndex]);
                var bindings = assembly.Bindings.ToDictionary(binding => binding.MemberId, StringComparer.Ordinal);
                foreach (var pose in assembly.Poses.Members)
                {
                    var binding = bindings[pose.Support.MemberId]; var id = regionId + "/" + binding.MemberId;
                    if (binding.Origin == KsProcgenRoomMemberOrigin.Infrastructure)
                        devices.Add(new(id, regionId, pose.Support.EntityPrototypeId, Cell(pose.Position), pose.QuarterTurns,
                            binding.CoreId == "Substation", pose.Support.Layer == KsProcgenPlacementLayer.Wall));
                    else consumers.Add(new(id, regionId, pose.Support.EntityPrototypeId, pose.Position, pose.Support.Layer));
                }
            }
        }
        var input = new KsProcgenElectricalRoutingInput(tiles.Keys, regions, devices, consumers, cables, doors, blocked, facts);
        if (!preparation.Context.TryPlanCaptured(request, input, Math.Min(1_000_000, work.RemainingElectricalWork),
                out var plan, out issue, out var routingWork)) { work.SpendElectrical(routingWork); return false; }
        if (!work.SpendElectrical(routingWork)) { issue = new("HybridElectricalWorkBudget", "Electrical routing exceeded its allowance."); return false; }
        var existing = cables.Select(cable => (cable.Cell, cable.Voltage)).ToHashSet(); var added = new List<EntityUid>();
        var pinnedCells = source.Rooms.Where(room => room.ConstantRegionId != null)
            .SelectMany(room => room.Instance.Terrain.Tiles.Select(tile => tile.Cell)).ToHashSet();
        if (plan!.Cables.Any(cable => pinnedCells.Contains(cable.Cell) && !existing.Contains((cable.Cell, cable.Voltage))))
        {
            issue = new("HybridElectricalConstantWrite", "New wires cannot change a pinned room.");
            return false;
        }
        foreach (var cable in plan.Cables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (existing.Contains((cable.Cell, cable.Voltage))) continue;
            if (!Spend() || allocations.Count >= maximumAllocations) { issue = new("HybridElectricalAllocationBudget", "Wire allocation exceeded its allowance."); return false; }
            if (!FrameMatches()) { issue = new("HybridElectricalFrameDrift", "The wire destination changed during the owned transaction."); return false; }
            if (!_prototypes.Matches(preparation.Prototypes, out issue)) return false;
            var uid = _prototypes.SpawnCaptured(preparation.Prototypes, cable.PrototypeId,
                new EntityCoordinates(gridUid, new Vector2(cable.Cell.X + 0.5f, cable.Cell.Y + 0.5f)));
            entities.Add(uid); added.Add(uid);
            intents.Add(new(cable.PrototypeId, new Vector2(cable.Cell.X + 0.5f, cable.Cell.Y + 0.5f), 0, KsProcgenOwnedSceneEntityKind.Cable) { Voltage = cable.Voltage });
            if (allocations.Count > maximumAllocations) { issue = new("HybridElectricalAllocationBudget", "Wire callbacks exceeded the allowance."); return false; }
        }
        if (!FrameMatches()) { issue = new("HybridElectricalFrameDrift", "The wire destination changed during placement."); return false; }
        var scene = new KsProcgenOwnedScene(tiles.Values, intents, assemblies, floor, blocked,
            electricalLayout: new(regions, doors), electricalProfile: preparation.Context.Profile);
        placed = new(plan, scene, entities.AsReadOnly(), assemblyMembers.AsReadOnly(), sources.AsReadOnly(), added.AsReadOnly(), preparation.Prototypes);
        return true;
    }

    private static Vector2i Cell(Vector2 position) => new((int) Math.Floor((double) position.X), (int) Math.Floor((double) position.Y));
}
