using Robust.Shared.Utility;

namespace Content.Shared._Starlight.Plumbing.Components;

/// <summary>
/// Adds dynamic connector sprites to plumbing machines.
/// Shows jagged connectors where nodes exist and switches layer to smooth ends version when connected.
/// </summary>
[RegisterComponent]
public sealed partial class PlumbingConnectorAppearanceComponent : Component
{
    // KS14 start: one RSI per pipe layer, like PipeAppearanceComponent, instead of one RSI moved by sprite offsets
    /// <summary>
    /// Sprites for disconnected (jagged) connectors, indexed by pipe layer. The state is a prefix: each side adds its name (ductConnectorNorth).
    /// </summary>
    [DataField]
    public SpriteSpecifier.Rsi[] Disconnected =
    [
        new(new("_KS14/Structures/Piping/Plumbing/duct_connectors.rsi"), "ductConnector"),
        new(new("_KS14/Structures/Piping/Plumbing/duct_connectors_alt1.rsi"), "ductConnector"),
        new(new("_KS14/Structures/Piping/Plumbing/duct_connectors_alt2.rsi"), "ductConnector"),
    ];

    /// <summary>
    /// Sprites for connected (smooth) connectors, indexed by pipe layer. The state is a prefix, as for <see cref="Disconnected"/>.
    /// </summary>
    [DataField]
    public SpriteSpecifier.Rsi[] Connected =
    [
        new(new("_KS14/Structures/Piping/Plumbing/duct_connectors.rsi"), "ductConnectorConnected"),
        new(new("_KS14/Structures/Piping/Plumbing/duct_connectors_alt1.rsi"), "ductConnectorConnected"),
        new(new("_KS14/Structures/Piping/Plumbing/duct_connectors_alt2.rsi"), "ductConnectorConnected"),
    ];
    // KS14 end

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
