using Robust.Shared.Utility;

namespace Content.Shared.Atmos.Components;

[RegisterComponent]
public sealed partial class PipeAppearanceComponent : Component
{
    [DataField]
    public SpriteSpecifier.Rsi[] Sprite = [new(new("Structures/Piping/Atmospherics/pipe.rsi"), "pipeConnector"),
        new(new("Structures/Piping/Atmospherics/pipe_alt1.rsi"), "pipeConnector"),
        new(new("Structures/Piping/Atmospherics/pipe_alt2.rsi"), "pipeConnector")];

    // KS14 start: manifolds whose nodes sit on several layers can't use AtmosPipeLayers (it moves every plumbing node onto one layer)
    /// <summary>
    ///     The number of pipe layers shown when the entity has no <see cref="AtmosPipeLayersComponent"/>.
    ///     Null means one.
    /// </summary>
    [DataField]
    public byte? FixedPipeLayers;
    // KS14 end
}
