using Content.Client._KS14.PopupLocalization;
using Content.Shared._KS14.Minigames.Deathmatch;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.Deathmatch;

/// <summary>
///     Fades the whole window to black as a deathmatch ends. The fade never outlives its reason: it goes as soon as the
///         player is no longer on an arena map (ghosted, returned to their body, disconnected) or its time is well past.
/// </summary>
public sealed partial class KsDeathmatchFadeSystem : EntitySystem
{
    /// <summary>How long after the fade is full that it is dropped regardless.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);

    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;

    /// <summary>The fade on screen, if any.</summary>
    public KsDeathmatchFadeControl? Fade { get; private set; }

    public override void Initialize()
    {
        base.Initialize();

        // Both keep themselves the window's top control each frame: the fade goes first, so the winner's popup stays
        //      readable over it.
        UpdatesBefore.Add(typeof(KsRainbowPopupSystem));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        RemoveFade();
    }

    /// <summary>How opaque the fade is at a time: 0 before it starts, 1 once it is over.</summary>
    public static float Alpha(TimeSpan now, TimeSpan startsAt, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            return now >= startsAt ? 1f : 0f;

        return (float) Math.Clamp((now - startsAt) / duration, 0d, 1d);
    }

    [SubscribeNetworkEvent]
    private void OnFade(KsDeathmatchFadeEvent args)
    {
        if (!OnArena())
            return;

        RemoveFade();
        Fade = new KsDeathmatchFadeControl(_gameTiming, args.StartsAt, args.Duration);
        _userInterfaceManager.RootControl.AddChild(Fade);
    }

    public override void FrameUpdate(float frameTime)
    {
        if (Fade == null)
            return;

        if (_gameTiming.CurTime > Fade.EndsAt + Grace || !OnArena())
        {
            RemoveFade();
            return;
        }

        // Over anything added to the window since, such as the HUD of a layout switched mid-fade.
        Fade.SetPositionLast();
    }

    private void RemoveFade()
    {
        Fade?.Orphan();
        Fade = null;
    }

    private bool OnArena()
    {
        return _playerManager.LocalEntity is { } entity
            && Transform(entity).MapUid is { } map
            && HasComp<KsDeathmatchArenaMapComponent>(map);
    }
}
