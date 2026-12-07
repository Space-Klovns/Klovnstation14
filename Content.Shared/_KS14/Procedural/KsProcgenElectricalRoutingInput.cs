using System.Collections.Frozen;
using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>Frozen complete-scene inputs for the shared router, including inspected existing equipment.</summary>
public sealed class KsProcgenElectricalRoutingInput
{
    public KsProcgenElectricalRoutingInput(IEnumerable<Vector2i> terrain, IEnumerable<KsProcgenThemedRegion> regions,
        IEnumerable<KsProcgenElectricalDevicePlacement> devices, IEnumerable<KsProcgenElectricalPlacement> placements,
        IEnumerable<KsProcgenElectricalCable> existingCables, IEnumerable<KsProcgenPartitionDoor> doors,
        IEnumerable<Vector2i> blocked, IReadOnlyDictionary<string, KsProcgenElectricalPrototypeFact> memberFacts)
    {
        Terrain = KsProcgenReadOnly.Copy(terrain.Distinct().OrderBy(cell => cell.Y).ThenBy(cell => cell.X));
        Themes = new() { Status = KsProcgenThemeAssignmentStatus.Selected, Regions = KsProcgenReadOnly.Copy(regions.Select(region => region with
            {
                FloorCells = KsProcgenReadOnly.Copy(region.FloorCells), WallCells = KsProcgenReadOnly.Copy(region.WallCells),
                ProtectedPassageCells = KsProcgenReadOnly.Copy(region.ProtectedPassageCells),
                SourceZoneIds = KsProcgenReadOnly.Copy(region.SourceZoneIds), EntranceGroupIds = KsProcgenReadOnly.Copy(region.EntranceGroupIds),
                UnplacedRequiredPacks = KsProcgenReadOnly.Copy(region.UnplacedRequiredPacks),
            })) };
        Devices = KsProcgenReadOnly.Copy(devices); Placements = KsProcgenReadOnly.Copy(placements);
        ExistingCables = KsProcgenReadOnly.Copy(existingCables); Doors = KsProcgenReadOnly.Copy(doors);
        Blocked = blocked.ToFrozenSet(); MemberFacts = memberFacts.ToFrozenDictionary(pair => pair.Key, pair => pair.Value with
            { Footprint = pair.Value.Footprint == null ? null : KsProcgenReadOnly.Copy(pair.Value.Footprint) }, StringComparer.Ordinal);
    }
    public IReadOnlyList<Vector2i> Terrain { get; }
    public KsProcgenThemeAssignmentResult Themes { get; }
    public IReadOnlyList<KsProcgenElectricalDevicePlacement> Devices { get; }
    public IReadOnlyList<KsProcgenElectricalPlacement> Placements { get; }
    public IReadOnlyList<KsProcgenElectricalCable> ExistingCables { get; }
    public IReadOnlyList<KsProcgenPartitionDoor> Doors { get; }
    public IReadOnlySet<Vector2i> Blocked { get; }
    public IReadOnlyDictionary<string, KsProcgenElectricalPrototypeFact> MemberFacts { get; }
}

public sealed partial class KsProcgenElectricalPlanningContext
{
    public bool TryPlanCaptured(KsProcgenRequestSnapshot request, KsProcgenElectricalRoutingInput input, int maximumWork,
        out KsProcgenElectricalPlan? plan, out KsProcgenIssue? issue, out int work)
    {
        plan = null; issue = null; work = 0;
        if (request == null || input == null || input.Terrain.Count > 65_536 || input.Placements.Count > 4096 ||
            input.Devices.Count > 256 || input.Themes.Regions.Count > 256 || input.ExistingCables.Count > 196_608 ||
            input.Doors.Count > 4096 || input.Blocked.Count > 65_536 || maximumWork is < 0 or > 1_000_000 ||
            !KsProcgenGeometry.TryNormalize(request.CopyRequest(), out var shape, out issue))
        { issue ??= new("InvalidCapturedElectricalInput", "Routing requires bounded complete-scene inputs."); return false; }
        var terrain = input.Terrain.ToHashSet();
        if (terrain.Any(cell => !shape!.ContainsTarget(cell) && !shape.ContainsEnvelope(cell)) ||
            input.Devices.Select(device => device.Id).Distinct(StringComparer.Ordinal).Count() != input.Devices.Count ||
            input.Placements.Select(placement => placement.Id).Distinct(StringComparer.Ordinal).Count() != input.Placements.Count ||
            input.ExistingCables.Any(cable => !terrain.Contains(cable.Cell)) ||
            input.ExistingCables.Select(cable => (cable.Cell, cable.Voltage)).Distinct().Count() != input.ExistingCables.Count ||
            input.Placements.Any(placement => !_facts.ContainsKey(placement.PrototypeId) || !Enum.IsDefined(placement.Layer) ||
                placement.Layer != KsProcgenPlacementLayer.Surface && placement.SurfaceAnchored != null) ||
            input.Themes.Regions.Any(region => region.FloorCells.Count == 0 || region.FloorCells.Any(cell => !terrain.Contains(cell))) ||
            input.MemberFacts.Any(pair => !input.Placements.Any(placement => placement.Id == pair.Key && placement.PrototypeId == pair.Value.PrototypeId) ||
                pair.Value.ReceptionRange is < 0 or > 64 || pair.Value.NominalWatts is { } watts && (!float.IsFinite(watts) || watts < 0f)))
        { issue = new("InvalidCapturedElectricalInput", "Native placements, facts and terrain must agree."); return false; }
        return TryPlan(request, shape!, input.Themes, null!, [], null!, maximumWork, out plan, out issue, out work, collected: input);
    }
}
