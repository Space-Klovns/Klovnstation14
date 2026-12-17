using Robust.Client.Graphics;

namespace Content.Client._KS14.BluespaceTear;

/// <summary>
///     The client's half of a bluespace tear still open: its own shader instance, uniforms and all. Client-only,
///         added as the tear is seen and taken off as it seals.
/// </summary>
[RegisterComponent, Access(typeof(KsBluespaceTearVisualsSystem))]
public sealed partial class KsBluespaceTearVisualsComponent : Component
{
    [ViewVariables]
    public ShaderInstance? Shader;

    /// <summary>
    ///     When the client first saw it, for a tear whose server stamp has not arrived.
    /// </summary>
    [ViewVariables]
    public TimeSpan SeenTime;

    /// <summary>
    ///     How far through it was as of the last frame, 0 to 1.
    /// </summary>
    [ViewVariables]
    public float Progress;

    /// <summary>
    ///     Per tear, so two side by side don't crack the same way.
    /// </summary>
    [ViewVariables]
    public float Seed;
}
