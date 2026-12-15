using Content.Client._KS14.Graphics;
using Content.Client._KS14.Portal;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Planet;

/// <summary>
///     Hands the views across a wrapping planet's edges from the viewport that renders them to
///         <see cref="KsPlanetWrapOverlay"/>, which draws them past the edges.
/// </summary>
/// <remarks>
///     The views are rendered by the viewport's portal pre-pass (<c>ScalingViewport.Klovn.PlanetWrap</c>), one per
///         edge in view, and only handed over once that pre-pass is done, as with portal windows.
/// </remarks>
public sealed partial class KsPlanetWrapRenderSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;

    public IClydeViewport? ActiveViewport { get; private set; }

    public IReadOnlyList<KsPortalDraw> ActiveDraws { get; private set; } = [];

    public override void Initialize()
    {
        base.Initialize();

        _overlayManager.AddOverlay(new KsPlanetWrapOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();

        ClearActive();
        _overlayManager.KsRemoveAndDisposeOverlay<KsPlanetWrapOverlay>();
    }

    /// <summary>
    ///     Points the overlay at the views of the viewport about to draw. Always paired with <see cref="ClearActive"/>.
    /// </summary>
    public void SetActive(IClydeViewport viewport, IReadOnlyList<KsPortalDraw> draws)
    {
        ActiveViewport = viewport;
        ActiveDraws = draws;
    }

    public void ClearActive()
    {
        ActiveViewport = null;
        ActiveDraws = [];
    }
}
