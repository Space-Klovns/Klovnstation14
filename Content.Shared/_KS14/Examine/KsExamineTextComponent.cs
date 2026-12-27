using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Examine;

/// <summary>
///     Fixed lines for something's examine text. For what never changes: a line that depends on the state of a component is
///         that component's own to push (<see cref="KsExamineExtensions.PushKsGroup"/>).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsExamineTextComponent : Component
{
    [DataField(required: true)]
    public List<KsExamineText> Texts = new();
}

[DataDefinition]
public sealed partial class KsExamineText
{
    /// <summary>
    ///     The line, markup allowed.
    /// </summary>
    [DataField(required: true)]
    public LocId Text;

    /// <summary>
    ///     Where the line goes: higher ones first, and those of one priority in the order they are listed. The bands every
    ///         fork line goes in are in <see cref="KsExaminePriority"/>.
    /// </summary>
    [DataField]
    public int Priority = KsExaminePriority.Property;

    /// <summary>
    ///     Whether the line is only there from close up.
    /// </summary>
    [DataField]
    public bool RequiresDetailsRange = true;
}
