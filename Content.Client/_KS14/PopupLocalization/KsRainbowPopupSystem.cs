using Content.Client._KS14.Graphics;
using Content.Shared._KS14.PopupLocalization;
using Robust.Client.Graphics;
using Robust.Shared.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PopupLocalization;

/// <summary>Shows <see cref="KsRainbowPopupEvent"/>s: big text whose letters cycle through the rainbow, then fade.</summary>
public sealed partial class KsRainbowPopupSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>Whether a rainbow popup is on screen.</summary>
    public bool Showing => _overlayManager.HasOverlay<KsRainbowPopupOverlay>();

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayManager.KsRemoveAndDisposeOverlay<KsRainbowPopupOverlay>();
    }

    /// <summary>A popup is about the body it was shown to: one that outlives it would show over the ghost the player went back to.</summary>
    [SubscribeLocalEvent]
    private void OnLocalPlayerAttached(LocalPlayerAttachedEvent args)
    {
        _overlayManager.KsRemoveAndDisposeOverlay<KsRainbowPopupOverlay>();
    }

    [SubscribeNetworkEvent]
    private void OnPopup(KsRainbowPopupEvent args)
    {
        if (!args.Message.TryFormat(EntityManager, out var text))
            return;

        if (!_overlayManager.TryGetOverlay<KsRainbowPopupOverlay>(out var overlay))
        {
            var font = new VectorFont(_resourceCache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-BoldItalic.ttf"), 56);
            overlay = new KsRainbowPopupOverlay(_gameTiming, font);
            _overlayManager.AddOverlay(overlay);
        }

        overlay.Add(text, args.StartsAt, args.Lifetime);
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_overlayManager.TryGetOverlay<KsRainbowPopupOverlay>(out var overlay) && overlay.Finished)
            _overlayManager.KsRemoveAndDisposeOverlay<KsRainbowPopupOverlay>();
    }
}
