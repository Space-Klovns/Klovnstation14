using Content.Client.Viewport;
using Robust.Client.Graphics;
using Robust.Shared.Maths;

namespace Content.Client._KS14.Eye;

/// <summary>
///     Guards for <see cref="IEyeManager"/>'s view bounds, which are wrong for one frame after the player is put into
///         another body.
/// </summary>
public static class KsEyeManagerExtensions
{
    /// <summary>
    ///     Whether the main viewport looks through <see cref="IEyeManager.CurrentEye"/>.
    ///         <see cref="IEyeManager.GetWorldViewbounds"/> maps the viewport's corners through the viewport's eye and
    ///         then rotates them by the current eye's rotation, so it is only right while the two are the same eye. They
    ///         are not for the frame the player is put into another body (back from an admin ghost, into a clone): the
    ///         attach has changed the current eye, but the viewport is only given it in
    ///         <c>ViewportUIController.FrameUpdate</c>, after the entity systems' frame update. Two eyes turned far
    ///         enough apart make a box whose left is past its right, a debug assertion.
    /// </summary>
    public static bool KsMainViewportShowsCurrentEye(this IEyeManager eyeManager)
    {
        return eyeManager.MainViewport is not ScalingViewport scalingViewport || scalingViewport.Eye == eyeManager.CurrentEye;
    }

    /// <summary>
    ///     <see cref="IEyeManager.GetWorldViewbounds"/>, or false for a frame it would be wrong
    ///         (<see cref="KsMainViewportShowsCurrentEye"/>).
    /// </summary>
    public static bool KsTryGetWorldViewbounds(this IEyeManager eyeManager, out Box2Rotated bounds)
    {
        if (!eyeManager.KsMainViewportShowsCurrentEye())
        {
            bounds = default;
            return false;
        }

        bounds = eyeManager.GetWorldViewbounds();
        return true;
    }

    /// <summary>
    ///     <see cref="IEyeManager.GetWorldViewport"/>, or false for a frame it would be wrong
    ///         (<see cref="KsMainViewportShowsCurrentEye"/>).
    /// </summary>
    public static bool KsTryGetWorldViewport(this IEyeManager eyeManager, out Box2 viewport)
    {
        if (!eyeManager.KsMainViewportShowsCurrentEye())
        {
            viewport = default;
            return false;
        }

        viewport = eyeManager.GetWorldViewport();
        return true;
    }
}
