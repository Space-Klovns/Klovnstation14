namespace Content.Client._KS14.ZLevel.Mapping;

/// <summary>
///     Whether the mapper sees the levels directly above and below their own drawn translucently over it, and how
///         strongly. Set from the z-level mapping window, turned off as mapping ends, and read by the viewport every frame
///         (<c>ScalingViewport.Klovn.ZLevelGhost.cs</c>).
/// </summary>
/// <remarks>
///     Client-only and changes nothing but this client's own view. A system rather than a field on the window's
///         controller, which lives for the whole process: a new connection makes a new system, so a reconnect can never
///         carry the preview over into a round.
/// </remarks>
public sealed partial class KsZLevelGhostPreviewSystem : EntitySystem
{
    public const float DefaultOpacity = 0.35f;

    /// <summary>
    ///     The faintest the preview goes. At zero it would cost its passes and show nothing.
    /// </summary>
    public const float MinOpacity = 0.05f;

    public bool Enabled { get; private set; }

    /// <summary>
    ///     How opaque each previewed level is drawn, <see cref="MinOpacity"/> to 1.
    /// </summary>
    public float Opacity { get; private set; } = DefaultOpacity;

    public void SetEnabled(bool enabled)
    {
        Enabled = enabled;
    }

    public void SetOpacity(float opacity)
    {
        if (!float.IsFinite(opacity))
            return;

        Opacity = Math.Clamp(opacity, MinOpacity, 1f);
    }
}
