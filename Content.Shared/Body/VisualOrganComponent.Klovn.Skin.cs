namespace Content.Shared.Body;

public sealed partial class VisualOrganComponent
{
    /// <summary>
    /// Whether the character's skin colour tints it: not for a limb that isn't flesh, as a chainsaw for an arm.
    /// </summary>
    [DataField]
    public bool KsMatchSkin = true;
}
