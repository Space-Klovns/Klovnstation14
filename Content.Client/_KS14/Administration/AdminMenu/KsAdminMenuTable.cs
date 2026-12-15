using Content.Client.Administration.UI.CustomControls;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Administration.AdminMenu;

/// <summary>
///     What the menu's two tables, the players and the bans, have in common: the stripes and the cells a header and its rows
///         are built from, so the columns line up and neither page writes the builders again.
/// </summary>
public static class KsAdminMenuTable
{
    public static readonly Color AltColor = Color.FromHex("#292B38");
    public static readonly Color DefaultColor = Color.FromHex("#2F2F3B");

    /// <summary>
    ///     The row background for the nth row.
    /// </summary>
    public static StyleBoxFlat Background(bool striped) => new(striped ? AltColor : DefaultColor);

    /// <summary>
    ///     A horizontal box for a header or a row, added to <paramref name="parent"/>.
    /// </summary>
    public static BoxContainer AddRow(Control parent, float separation)
    {
        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            SeparationOverride = (int) separation,
        };
        parent.AddChild(row);
        return row;
    }

    /// <summary>
    ///     A cell of a fixed width that elides what does not fit.
    /// </summary>
    public static Label AddFixed(BoxContainer row, string text, float width)
    {
        AddSeparator(row);
        var label = new Label { Text = text, SetWidth = width, ClipText = true };
        row.AddChild(label);
        return label;
    }

    /// <summary>
    ///     A cell that shares the room left by <paramref name="ratio"/> and elides what does not fit.
    /// </summary>
    public static Label AddText(BoxContainer row, string text, float ratio)
    {
        AddSeparator(row);
        var label = new Label
        {
            Text = text,
            HorizontalExpand = true,
            SizeFlagsStretchRatio = ratio,
            ClipText = true,
        };
        row.AddChild(label);
        return label;
    }

    /// <summary>
    ///     The gap between two columns, which is empty.
    /// </summary>
    public static void AddSeparator(BoxContainer row)
    {
        if (row.ChildCount > 0)
            row.AddChild(new VSeparator { PanelOverride = new StyleBoxEmpty() });
    }
}
