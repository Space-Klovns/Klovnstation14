using Robust.Shared.Graphics;

namespace Content.Client._KS14.ZLevel;

/// <summary>
///     What the z-level renderer is drawing right now, for overlays that can do less work on a lower z-level.
/// </summary>
/// <remarks>
///     Static so overlays can ask without looking anything up, as with
///         <see cref="Content.Client._KS14.Portal.KsPortalRenderSystem.PassActive"/>.
/// </remarks>
public static class KsZLevelRenderPass
{
    /// <summary>
    ///     Whether a z-level below the viewer's is being rendered. It is scaled down and blurred afterwards, so
    ///         soft effects (ambient occlusion, bloom) can be drawn at a fraction of the resolution.
    /// </summary>
    public static bool LowerLevel { get; internal set; }

    /// <summary>
    ///     Whether a z-level is being rendered to be composited by its alpha: to capture its light and floor for the
    ///         z-level below, or as a mapper's translucent preview of another level. Either reads the colour image's alpha
    ///         as where the level has something, so anything that writes alpha where there's nothing must skip it.
    /// </summary>
    public static bool Capture { get; internal set; }

    /// <summary>
    ///     Whether what is being rendered is a lift between levels above the viewer. It goes over the viewer's own level,
    ///         after it and after everything drawn over that.
    /// </summary>
    public static bool OverheadGap { get; internal set; }

    /// <summary>
    ///     The real eye the pass being rendered is for, null outside these passes. The viewport's own eye is often a
    ///         stand-in for it: on every level but the viewer's, and on theirs too while they are between levels. An
    ///         overlay about whoever looks through the view asks for this one, or the viewport's if it is null.
    /// </summary>
    public static IEye? ViewEye { get; internal set; }
}
