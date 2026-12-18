using Content.Client._KS14.Tgui.Controls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.Client._KS14.ZLevel.Mapping;

/// <summary>
///     The slot at one end of the stack, above its top or below its bottom, where a level can be added: a new empty one,
///         or an existing map linked in by its id. Drawn as a dashed end of the rail, so it reads as the place the new
///         level will go.
/// </summary>
public sealed class KsZLevelMappingSlotRow : BoxContainer
{
    public KsZLevelMappingSlotRow(bool above)
    {
        Orientation = LayoutOrientation.Horizontal;
        SeparationOverride = 4;
        Above = above;

        Rail = new KsZLevelMappingRail
        {
            Node = KsZLevelMappingRailNode.Slot,
            Gap = above ? 0f : KsZLevelMappingRow.MinimumGap,
            LineAbove = !above,
            LineBelow = above,
        };

        AddButton = new KsTguiButton
        {
            Icon = KsTguiIcons.Plus,
            Text = Loc.GetString(above ? "ks-zlevel-mapping-add-above" : "ks-zlevel-mapping-add-below"),
            Color = KsTguiColor.Teal,
            VerticalAlignment = VAlignment.Center,
        };

        LinkIcon = new KsTguiIcon
        {
            Glyph = KsTguiIcons.Link,
            IconColor = Content.Client._KS14.Tgui.KsTguiPalettes.Label,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Pass,
            ToolTip = Loc.GetString("ks-zlevel-mapping-link-tooltip"),
        };

        MapIdEdit = new LineEdit
        {
            PlaceHolder = Loc.GetString("ks-zlevel-mapping-link-map-id"),
            MinWidth = 64f,
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
        };

        LinkButton = new KsTguiButton
        {
            Icon = KsTguiIcons.Link,
            ToolTip = Loc.GetString(above ? "ks-zlevel-mapping-link-above" : "ks-zlevel-mapping-link-below"),
            VerticalAlignment = VAlignment.Center,
        };

        var body = new BoxContainer
        {
            Orientation = LayoutOrientation.Horizontal,
            SeparationOverride = 4,
            HorizontalExpand = true,
            Margin = new Thickness(0f, Rail.Gap, 0f, 0f),
        };
        body.AddChild(AddButton);
        body.AddChild(new Control { MinWidth = 8f });
        body.AddChild(LinkIcon);
        body.AddChild(MapIdEdit);
        body.AddChild(LinkButton);

        AddChild(Rail);
        AddChild(body);

        AddButton.OnPressed += _ => AddRequested?.Invoke();
        LinkButton.OnPressed += _ => LinkRequested?.Invoke(MapIdEdit.Text);
        MapIdEdit.OnTextEntered += args => LinkRequested?.Invoke(args.Text);
    }

    public bool Above { get; }

    public KsZLevelMappingRail Rail { get; }

    public KsTguiButton AddButton { get; }

    public KsTguiIcon LinkIcon { get; }

    public LineEdit MapIdEdit { get; }

    public KsTguiButton LinkButton { get; }

    public event Action? AddRequested;

    /// <summary>
    ///     The mapper asked to link the map with the id typed, as it was typed.
    /// </summary>
    public event Action<string>? LinkRequested;

    public void SetDisabled(bool disabled)
    {
        AddButton.Disabled = disabled;
        LinkButton.Disabled = disabled;
        MapIdEdit.Editable = !disabled;
    }
}
