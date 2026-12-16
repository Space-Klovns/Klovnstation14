using Robust.Shared.Utility;

namespace Content.Shared._Starlight.Plumbing.Components;

/// <summary>
/// Adds dynamic connector sprites to plumbing machines.
/// Shows jagged connectors where nodes exist and switches layer to smooth ends version when connected.
/// </summary>
[RegisterComponent]
public sealed partial class PlumbingConnectorAppearanceComponent : Component
{
    /// <summary>
    /// Sprite for disconnected (jagged) connectors.
    /// </summary>
    [DataField]
    public SpriteSpecifier.Rsi Disconnected = new(new("_KS14/Structures/Piping/Plumbing/plumbers.rsi" /* KS14: _Starlight -> _KS14, moved plumbing sprites */), "ductConnector");

    /// <summary>
    /// Sprite for connected (smooth) connectors - overlays disconnected state.
    /// </summary>
    [DataField]
    public SpriteSpecifier.Rsi Connected = new(new("_KS14/Structures/Piping/Plumbing/plumbers.rsi" /* KS14: _Starlight -> _KS14, moved plumbing sprites */), "ductConnector_connected");

    /// <summary>
    /// Offset from center for connector sprites. Used so jagged ends stick out from under a machine to be visible under big sprites.
    /// </summary>
    [DataField]
    public float Offset;

    /// <summary>
    /// Node names that should be colored as mixing inlets (green).
    /// Configured per-entity in YAML, matching how inlets/outlets are classified by component data.
    /// </summary>
    [DataField]
    public HashSet<string> MixingInletNames = new();

    // KS14
    [DataField]
    public bool CoverableBySubfloor = true;
}
