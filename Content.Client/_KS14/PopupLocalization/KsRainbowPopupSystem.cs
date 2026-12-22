using Content.Shared._KS14.PopupLocalization;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PopupLocalization;

/// <summary>Shows <see cref="KsRainbowPopupEvent"/>s: big text whose letters cycle through the rainbow, then fade.</summary>
public sealed partial class KsRainbowPopupSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private IResourceCache _resourceCache = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    private KsRainbowPopupControl? _control;

    /// <summary>Whether a rainbow popup is on screen.</summary>
    public bool Showing => _control != null;

    public override void Shutdown()
    {
        base.Shutdown();
        RemoveControl();
    }

    /// <summary>A popup is about the body it was shown to: one that outlives it would show over the ghost the player went back to.</summary>
    [SubscribeLocalEvent]
    private void OnLocalPlayerAttached(LocalPlayerAttachedEvent args)
    {
        RemoveControl();
    }

    [SubscribeNetworkEvent]
    private void OnPopup(KsRainbowPopupEvent args)
    {
        if (!args.Message.TryFormat(EntityManager, out var text))
            return;

        if (_control == null)
        {
            var font = new VectorFont(_resourceCache.GetResource<FontResource>("/Fonts/NotoSans/NotoSans-BoldItalic.ttf"), 56);
            _control = new KsRainbowPopupControl(_gameTiming, font);
            _userInterfaceManager.RootControl.AddChild(_control);
        }

        _control.Add(text, args.StartsAt, args.Lifetime);
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_control == null)
            return;

        if (_control.Finished)
        {
            RemoveControl();
            return;
        }

        // Over the whole UI, a screen fade included: that one keeps itself on top earlier in the frame.
        _control.SetPositionLast();
    }

    private void RemoveControl()
    {
        _control?.Orphan();
        _control = null;
    }
}
