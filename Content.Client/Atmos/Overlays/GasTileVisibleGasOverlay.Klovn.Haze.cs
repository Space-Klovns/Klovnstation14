using Content.Client.Atmos.EntitySystems;
using Robust.Client.Graphics;

namespace Content.Client.Atmos.Overlays;

public sealed partial class GasTileVisibleGasOverlay
{
    /// <summary>
    ///     Haze needs to know from where it is seen. Every viewport comes through here right before <see cref="Draw"/>.
    /// </summary>
    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _entManager.System<GasTileOverlaySystem>().KsHazeEye = args.Viewport.Eye;
        return base.BeforeDraw(args);
    }
}
