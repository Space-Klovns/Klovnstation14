namespace Content.Shared._KS14.Procedural;

/// <summary>
/// Work already reported by completed/cancelled child stages. This is not a total CPU or
/// allocation measurement; normalization, catalog callbacks and unmetered legacy stages remain separate.
/// </summary>
public sealed record KsProcgenGeometryCancellationWork
{
    public int PackingSearchNodes { get; init; }
    public int PackingCandidateProbes { get; init; }
    public int PackingRouteExpandedCells { get; init; }
    public int PackingRoomTransitWork { get; init; }
    public int PackingRejectionWork { get; init; }
    public int PackingGeometryWorkVersion => KsProcgenPackingBudgets.CurrentGeometryWorkVersion;
    public int PackingGeometryWork { get; init; }
    public int PartitionMergeAttempts { get; init; }
    public int PartitionExpandedCells { get; init; }
    public int PartitionSeamProbes { get; init; }
    public long FurnishingCandidateProbes { get; init; }
    public long RelationPathExpandedCells { get; init; }
    public long CleanPathExpandedCells { get; init; }
    public long MandatoryBacktracks { get; init; }
    public long LightingExpandedCells { get; init; }
    public long LightingFixtureSelections { get; init; }
}

public static partial class KsProcgenGeometryPipeline
{
    private sealed class PipelineWork
    {
        public KsProcgenPackingResult? Packing;
        public KsProcgenPartitionResult? Partition;
        public long FurnishingProbes;
        public long RelationExpanded;
        public long CleanExpanded;
        public long MandatoryBacktracks;
        public long LightingExpanded;
        public long FixtureSelections;

        public KsProcgenGeometryCancellationWork Snapshot() => new()
        {
            PackingSearchNodes = Packing?.SearchNodes ?? 0,
            PackingCandidateProbes = Packing?.CandidateProbes ?? 0,
            PackingRouteExpandedCells = Packing?.RouteExpandedCells ?? 0,
            PackingRoomTransitWork = Packing?.RoomTransitWork ?? 0,
            PackingRejectionWork = Packing?.RejectionWork ?? 0,
            PackingGeometryWork = Packing?.GeometryWork ?? 0,
            PartitionMergeAttempts = Partition?.MergeAttempts ?? 0,
            PartitionExpandedCells = Partition?.ExpandedCells ?? 0,
            PartitionSeamProbes = Partition?.SeamProbes ?? 0,
            FurnishingCandidateProbes = FurnishingProbes,
            RelationPathExpandedCells = RelationExpanded,
            CleanPathExpandedCells = CleanExpanded,
            MandatoryBacktracks = MandatoryBacktracks,
            LightingExpandedCells = LightingExpanded,
            LightingFixtureSelections = FixtureSelections,
        };
    }
}
