using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Profiling;

namespace Content.Client._KS14.ClientBench;

/// <summary>
///     Draws nothing. The client benchmark puts one between every two overlays, so that the time from one marker to
///         the next is what the overlay between them cost.
/// </summary>
public abstract class KsClientBenchMarkerOverlay : Overlay
{
    // Left out: entity space, as ZIndex there is compared with sprite draw depths and so can't be renumbered, and grid
    //     space, which only takes a GridOverlay.
    public const OverlaySpace MarkedSpaces = OverlaySpace.ScreenSpace
        | OverlaySpace.WorldSpace
        | OverlaySpace.WorldSpaceBelowFOV
        | OverlaySpace.WorldSpaceBelowEntities
        | OverlaySpace.ScreenSpaceBelowWorld
        | OverlaySpace.WorldSpaceBelowWorld
        | OverlaySpace.BeforeLighting;

    public override OverlaySpace Space => MarkedSpaces;

    public Recorder Record = default!;

    /// <summary>
    ///     What comes just before this marker, or null for the first marker.
    /// </summary>
    public Overlay? Measured;

    protected override void Draw(in OverlayDrawArgs args)
    {
        Record.Mark(Measured, args.Space);
    }

    public sealed class Recorder
    {
        public readonly Dictionary<(Overlay Overlay, OverlaySpace Space), (int Count, double Seconds, long Alloc)> Samples = new();

        private ProfSampler _sampler = ProfSampler.StartNew();

        public void Mark(Overlay? overlay, OverlaySpace space)
        {
            if (overlay != null && (overlay.Space & space) != 0)
            {
                var alloc = _sampler.ElapsedAlloc;
                var seconds = _sampler.Elapsed.TotalSeconds;
                Samples.TryGetValue((overlay, space), out var sample);
                Samples[(overlay, space)] = (sample.Count + 1, sample.Seconds + seconds, sample.Alloc + alloc);
            }

            _sampler.Restart();
        }
    }

    /// <summary>
    ///     Makes distinct marker types, as the overlay manager holds one overlay of each type.
    /// </summary>
    public static void Create(List<KsClientBenchMarkerOverlay> markers, int depth)
    {
        Create<int>(markers, depth);
    }

    private static void Create<T>(List<KsClientBenchMarkerOverlay> markers, int depth)
    {
        if (depth == 0)
        {
            markers.Add(new Marker<T>());
            return;
        }

        Create<Zero<T>>(markers, depth - 1);
        Create<One<T>>(markers, depth - 1);
    }

    private sealed class Zero<T>;

    private sealed class One<T>;

    private sealed class Marker<T> : KsClientBenchMarkerOverlay;
}
