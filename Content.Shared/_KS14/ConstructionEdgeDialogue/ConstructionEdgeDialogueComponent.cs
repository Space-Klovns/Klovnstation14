using Robust.Shared.Utility;

namespace Content.Shared._KS14.ConstructionEdgeDialogue;

/// <summary>
///     Gives something under construction a radial menu, on alt-click, of what can be done to it next
///         (the server's <c>ConstructionEdgeDialogueSystem</c>; picks are handled by <see cref="KsConstructionEdgeMenuSystem"/>).
/// </summary>
[RegisterComponent]
public sealed partial class ConstructionEdgeDialogueComponent : Component
{
    /// <summary>
    ///     The alt-click verb's text.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadWrite)]
    public LocId Loc = "220";

    /// <summary>
    ///     Nodes whose edges are offered.
    /// </summary>
    [DataField]
    public HashSet<string> NodeNames = [];

    /// <summary>
    ///     Edge targets never offered.
    /// </summary>
    [DataField]
    public HashSet<string> BlacklistedTargets = [];

    /// <summary>
    ///     Prefix of an edge's label, before its target node's name with spaces made dashes.
    /// </summary>
    [DataField]
    public string LabelPrefix = "ks-construction-option-";

    /// <summary>
    ///     What to show for an edge to each target node. One without shows the organ it works on, if any, else the tool
    ///         its next step takes.
    /// </summary>
    [DataField]
    public Dictionary<string, SpriteSpecifier> NodeIcons = new();

    /// <summary>
    ///     Buttons that open a ring of the options under them, as a body part with what can be done to it, in order.
    ///         Other systems' options can go under them too.
    /// </summary>
    [DataField]
    public List<KsConstructionEdgeMenuGroupData> Groups = new();

    /// <summary>
    ///     The <see cref="Groups"/> id an edge to each target node is under. One without is at the top of the menu.
    /// </summary>
    [DataField]
    public Dictionary<string, string> NodeGroups = new();

    /// <summary>
    ///     Who last opened the menu, for whom it opens again after each step.
    /// </summary>
    [ViewVariables]
    public EntityUid? User;

    /// <summary>
    ///     The group of the edge last picked, which the menu opens at when it comes back after it, as the head after
    ///         sawing the skull open.
    /// </summary>
    [ViewVariables]
    public string? LastGroup;
}

[DataDefinition]
public sealed partial class KsConstructionEdgeMenuGroupData
{
    [DataField(required: true)]
    public string Id = default!;

    [DataField(required: true)]
    public LocId Label;

    [DataField(required: true)]
    public SpriteSpecifier Icon = default!;
}
