using Content.Client._KS14.Graphics;
using Content.Shared._KS14.Minigames.Deathmatch;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.Deathmatch;

/// <summary>
///     Fades the screen to black as a deathmatch ends. The fade never outlives its reason: it goes as soon as the
///         player is no longer on an arena map (ghosted, returned to their body, disconnected) or its time is well past.
/// </summary>
public sealed partial class KsDeathmatchFadeSystem : EntitySystem
{
    /// <summary>How long after the fade is full that it is dropped regardless.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<KsDeathmatchFadeEvent>(OnFade);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlayManager.KsRemoveAndDisposeOverlay<KsDeathmatchFadeOverlay>();
    }

    /// <summary>How opaque the fade is at a time: 0 before it starts, 1 once it is over.</summary>
    public static float Alpha(TimeSpan now, TimeSpan startsAt, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return now >= startsAt ? 1f : 0f;

        return (float) Math.Clamp((now - startsAt) / duration, 0d, 1d);
    }

    private void OnFade(KsDeathmatchFadeEvent args)
    {
        if (!OnArena())
            return;

        _overlayManager.KsRemoveAndDisposeOverlay<KsDeathmatchFadeOverlay>();
        _overlayManager.AddOverlay(new KsDeathmatchFadeOverlay(_gameTiming, args.StartsAt, args.Duration));
    }

    public override void FrameUpdate(float frameTime)
    {
        if (!_overlayManager.TryGetOverlay<KsDeathmatchFadeOverlay>(out var overlay))
            return;

        if (_gameTiming.CurTime > overlay.EndsAt + Grace || !OnArena())
            _overlayManager.KsRemoveAndDisposeOverlay<KsDeathmatchFadeOverlay>();
    }

    private bool OnArena()
    {
        return _playerManager.LocalEntity is { } entity
            && Transform(entity).MapUid is { } map
            && HasComp<KsDeathmatchArenaMapComponent>(map);
    }
}
