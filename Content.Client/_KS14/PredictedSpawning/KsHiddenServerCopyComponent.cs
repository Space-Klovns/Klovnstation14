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
}
