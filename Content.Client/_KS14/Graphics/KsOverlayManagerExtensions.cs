using Robust.Client.Graphics;

namespace Content.Client._KS14.Graphics;

public static class KsOverlayManagerExtensions
{
    /// <summary>
    ///     Removes the overlay of type <typeparamref name="T"/>, if one is added, and disposes it.
    /// </summary>
    /// <remarks>
    ///     <see cref="IOverlayManager.RemoveOverlay{T}"/> only drops the manager's reference; it never disposes the
    ///     overlay, so cvar subscriptions an overlay undoes in <c>DisposeBehavior</c> stay registered, holding the
    ///     overlay and whatever it references for as long as the process runs. Use this wherever the overlay was made
    ///     by the caller and nothing else will dispose it.
    /// </remarks>
    /// <returns>Whether an overlay of that type was added.</returns>
    public static bool KsRemoveAndDisposeOverlay<T>(this IOverlayManager overlayManager) where T : Overlay
    {
        if (!overlayManager.TryGetOverlay<T>(out var overlay))
            return false;

        overlayManager.RemoveOverlay(overlay);
        overlay.Dispose();
        return true;
    }
}
