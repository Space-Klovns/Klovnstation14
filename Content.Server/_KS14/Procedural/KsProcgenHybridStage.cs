using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural;

/// <summary>One private scene containing copied rooms and generated residuals. Operation/publication are separate.</summary>
internal sealed class KsProcgenHybridStage : KsProcgenStageHandle
{
    internal KsProcgenHybridStage(MapId mapId, EntityUid mapUid, EntityUid gridUid, List<EntityUid> allocations,
        int maximumAllocations, KsProcgenRequestSnapshot request, KsProcgenRoomEntityExtraction extraction,
        KsProcgenInstantiatedLayout source, KsProcgenLayoutConnectivity connectivity,
        IReadOnlyList<KsProcgenOwnedStageSystem.PlacedScene> generated, int maximumReferenceWork,
        KsProcgenSourceWorkLedger? work, KsProcgenGeneratedPlanningWork generatedWork, KsProcgenAtmosphereProfile? themeAtmosphere,
        KsProcgenHybridElectricalPlacement? electrical)
        : base(mapId, mapUid, KsProcgenStageKind.Hybrid, allocations, maximumAllocations)
    {
        GridUid = gridUid; Request = request; Extraction = extraction; Connectivity = connectivity;
        GeneratedWork = generatedWork; ThemeAtmosphere = themeAtmosphere; ElectricalPlacement = electrical;
        Rooms = Array.AsReadOnly(source.Rooms.ToArray()); Generated = Array.AsReadOnly(generated.ToArray());
        PackingDecision = source.Packing; MaximumReferenceWork = maximumReferenceWork;
        ReferenceWorkUsed = source.ReferenceReadbackWork; SourceWork = work;
        TerrainCells = Rooms.Sum(room => room.Instance.Terrain.Tiles.Count) + Generated.Sum(part => part.Scene.Tiles.Count);
        _members = Rooms.SelectMany(room => room.Instance.Members.Values)
            .Concat(Generated.SelectMany(part => part.Entities.Concat(part.Assemblies.SelectMany(assembly => assembly.Values))))
            .Concat(electrical?.NewCables ?? []).Append(mapUid).Append(gridUid).ToHashSet();
    }

    internal KsProcgenHybridElectricalPlacement? ElectricalPlacement { get; }
    internal KsProcgenInitialElectricalReceipt? InitialElectrical { get; set; }
    internal KsProcgenGeneratedPlanningWork GeneratedWork { get; }
    internal KsProcgenAtmosphereProfile? ThemeAtmosphere { get; }
    internal KsProcgenGasBindingResult? Gas { get; set; }
    internal KsProcgenInitialAtmosphereReceipt? InitialAtmosphere { get; set; }
    internal EntityUid GridUid { get; }
    internal KsProcgenRequestSnapshot Request { get; }
    internal KsProcgenRoomEntityExtraction Extraction { get; }
    internal KsProcgenLayoutConnectivity Connectivity { get; }
    internal IReadOnlyList<KsProcgenSelectedRoomInstance> Rooms { get; }
    internal IReadOnlyList<KsProcgenOwnedStageSystem.PlacedScene> Generated { get; }
    internal KsProcgenPackingResult PackingDecision { get; }
    internal KsProcgenSourceWorkLedger? SourceWork { get; }
    internal int TerrainCells { get; }
    internal int MaximumReferenceWork { get; }
    internal int ReferenceWorkUsed { get; private set; }
    private readonly HashSet<EntityUid> _members;
    internal bool HasExactMembers(IEnumerable<EntityUid> members) => _members.SetEquals(members);
    internal bool HasMember(EntityUid uid) => _members.Contains(uid);
    internal void ChargeReferenceWork(int used) => ReferenceWorkUsed += used;
    internal bool EngineAccessVerified => false;
    internal bool GasClosureVerified => false;
    internal bool Published => false;
}
