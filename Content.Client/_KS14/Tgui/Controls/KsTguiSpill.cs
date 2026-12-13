namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     Layout for text that is wider than the column it hangs under: the column stays only as wide as its core (a dial, an
///         icon), and the wider text is centred under the core so it spills to both sides, under whatever is beside it,
///         instead of widening the column and pushing the neighbours away. <see cref="Span"/> is the arithmetic for a
///         control that arranges the spilling child itself (<see cref="KsTguiKnob"/>'s readout); <see cref="KsTguiSpillBox"/>
///         is the container for anything else: put the core in <see cref="KsTguiSpillBox.Core"/> and the text in
///         <see cref="KsTguiSpillBox.Spill"/>. The spill is drawn over the neighbours' empty space only; nothing clips it, so
///         leave that row free beside the box.
/// </summary>
public static class KsTguiSpill
{
    /// <summary>
    ///     The span along x of a child that is centred under a core <paramref name="coreWidth"/> wide, as wide as
    ///         <paramref name="childWidth"/> and at least as wide as the core: its left edge from the core's left (negative
    ///         when it spills) and its width.
    /// </summary>
    public static (float Left, float Width) Span(float coreWidth, float childWidth)
    {
        var width = MathF.Max(coreWidth, childWidth);
        return ((coreWidth - width) / 2f, width);
    }
}
