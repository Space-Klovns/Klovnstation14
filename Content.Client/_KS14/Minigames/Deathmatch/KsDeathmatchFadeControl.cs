using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Minigames.Deathmatch;

/// <summary>
///     Black over the whole window, the UI included, ramping from clear to opaque across the fade. A control rather than a
///         screen-space overlay, which is drawn inside the game viewport only and so leaves the HUD and chat uncovered.
///         Added and kept on top by <see cref="KsDeathmatchFadeSystem"/>.
/// </summary>
public sealed class KsDeathmatchFadeControl : Control
{
    private readonly IGameTiming _timing;
    private readonly TimeSpan _startsAt;
    private readonly TimeSpan _duration;

    public KsDeathmatchFadeControl(IGameTiming timing, TimeSpan startsAt, TimeSpan duration)
    {
        _timing = timing;
        _startsAt = startsAt;
        _duration = duration;

        // Decorative: whatever is under it keeps its clicks.
        MouseFilter = MouseFilterMode.Ignore;
    }

    /// <summary>When the fade is fully black.</summary>
    public TimeSpan EndsAt => _startsAt + _duration;

    /// <summary>How opaque the fade is now.</summary>
    public float Alpha => KsDeathmatchFadeSystem.Alpha(_timing.CurTime, _startsAt, _duration);

    protected override void Draw(DrawingHandleScreen handle)
    {
        base.Draw(handle);

        var alpha = Alpha;
        if (alpha > 0f)
            handle.DrawRect(PixelSizeBox, Color.Black.WithAlpha(alpha));
    }
}
