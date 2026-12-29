using Content.Shared.Guidebook;
using Robust.Shared.Prototypes;

namespace Content.Client.Guidebook.Controls;

public sealed partial class GuidebookWindow
{
    /// <summary>
    ///     The page being shown, if any is.
    /// </summary>
    public ProtoId<GuideEntryPrototype>? KsOpenPage => Placeholder.Visible ? (ProtoId<GuideEntryPrototype>?)null : LastEntry;
}
