namespace Content.Client._KS14.PredictedSpawning;

/// <summary>
///     On a server copy hidden on this client, which keeps its own: what hiding it switched off, to be switched on again if it
///         is released. Client-only.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsPredictedSpawnSystem))]
public sealed partial class KsHiddenServerCopyComponent : Component
{
    [ViewVariables]
    public bool SpriteHidden;

    [ViewVariables]
    public bool LightDisabled;

    /// <summary>
    ///     Whether this copy was reflected where this client's own was not, and is shown in its place from then on.
    /// </summary>
    [ViewVariables]
    public bool TakenOver;
}
