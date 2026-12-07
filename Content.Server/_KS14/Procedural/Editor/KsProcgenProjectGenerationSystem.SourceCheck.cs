using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

internal sealed record KsProcgenProjectSourceCheck(string DocumentId, int Revision, int Rooms, int ConstantRooms, int Members,
    int TerrainCells, int ResidualCells, int OrientationProbes, int MemberProbes,
    IReadOnlyList<KsProcgenRejectedLayoutOrientation> RejectedOrientations);

public sealed partial class KsProcgenProjectGenerationSystem
{
    [Dependency] private KsProcgenLayoutInstantiationSystem _layouts = default!;

    /// <summary>Prepare the source portion of an archived area without materializing a scene.</summary>
    internal bool TryCheckStoredSources(string key, string areaId, out KsProcgenProjectSourceCheck? result,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        result = null;
        issue = null;
        if (_active || _operations.Active)
        {
            issue = new("ProjectSourceCheckBusy", "Another project or stage operation is active.");
            return false;
        }
        _active = true;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_library.TryLoadForGeneration(key, out var project, out _, out var maps, out var extraction,
                    out issue, cancellationToken: cancellationToken)) return false;
            if (!project!.TryArea(areaId, out var area))
            {
                issue = new("ProjectSourceCheckMissingArea", "The saved project has no area with that ID.");
                return false;
            }
            if (!area!.RequiresRoomMaps || maps == null)
            {
                issue = new("ProjectSourceCheckRoomMapsRequired", "Source checking requires an area with archived room maps.");
                return false;
            }
            if (extraction == null && !_maps.TryExtractRoomEntities(project, maps, out extraction, out issue,
                    cancellationToken: cancellationToken)) return false;
            // Project generation allows 256 allocations per area, including its map root and grid.
            if (!_layouts.TryPrepare(project, areaId, maps, extraction!, maximumMembers: 254, out var prepared, out issue,
                    cancellationToken: cancellationToken)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            result = new(project.DocumentId, project.Revision, prepared!.RoomCount, prepared.ConstantRoomCount, prepared.EntityCount,
                prepared.TerrainCellCount, prepared.GeneratedCells.Count, prepared.Eligibility.OrientationProbes,
                prepared.Eligibility.MemberProbes, prepared.Eligibility.Rejected);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            issue = new("ProjectSourceCheckCancelled", "Source checking was cancelled.");
            return false;
        }
        finally { _active = false; }
    }
}
