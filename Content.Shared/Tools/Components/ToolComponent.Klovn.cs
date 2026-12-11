using Robust.Shared.Prototypes;

namespace Content.Shared.Tools.Components;

public sealed partial class ToolComponent
{
    /// <summary>
    ///     KS14: multiplies the time this tool takes when used for one of these qualities, on top of
    ///     <see cref="SpeedModifier"/>. For a tool that can stand in for another but isn't made for it, such as
    ///     wirecutters used as a hemostat (<c>Clamping: 1.5</c>).
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<ToolQualityPrototype>, float> KsQualityDelayMultipliers = new();

    /// <summary>
    ///     KS14: play <see cref="UseSound"/> as the work starts rather than when it's done, such as surgical tools.
    /// </summary>
    [DataField]
    public bool KsSoundOnStart;
}
