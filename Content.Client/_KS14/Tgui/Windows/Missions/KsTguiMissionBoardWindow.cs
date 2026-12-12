using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Content.Shared._KS14.Extraction.Missions;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Tgui.Windows.Missions;

/// <summary>
///     The fence's board: a notice, then one Section listing every posted mission with its item's sprite, what to do,
///         what it pays, and, once somebody has done it, who. Only shows: the bound user interface passes it the lines
///         and it never sends anything.
/// </summary>
public sealed class KsTguiMissionBoardWindow : FancyWindow
{
    private static readonly Vector2 DefaultSize = new(420f, 340f);

    private readonly KsTguiSection _listSection;
    private readonly BoxContainer _rowsBox;
    private readonly KsTguiNoticeBox _emptyNotice;

    public IReadOnlyList<KsTguiImageButton> Rows => _rows;
    private readonly List<KsTguiImageButton> _rows = new();

    public bool EmptyNoticeShown => _emptyNotice.Visible;

    public KsTguiMissionBoardWindow()
    {
        MinSize = new Vector2(320f, 200f);
        SetSize = DefaultSize;
        Title = Loc.GetString("ks-tgui-mission-board-title");

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
            HorizontalExpand = true,
            VerticalExpand = true,
        };
        root.AddChild(new KsTguiNoticeBox { Text = Loc.GetString("ks-tgui-mission-board-intro"), NoticeColor = KsTguiNoticeColor.Info });

        _listSection = new KsTguiSection
        {
            Title = Loc.GetString("ks-tgui-mission-board-work"),
            Fill = true,
            Scrollable = true,
        };
        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2,
            HorizontalExpand = true,
        };
        _emptyNotice = new KsTguiNoticeBox { Text = Loc.GetString("ks-extraction-mission-board-empty"), NoticeColor = KsTguiNoticeColor.Info };
        body.AddChild(_emptyNotice);
        _rowsBox = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 2, HorizontalExpand = true };
        body.AddChild(_rowsBox);
        _listSection.AddChild(body);
        root.AddChild(_listSection);

        ContentsContainer.AddChild(root);
    }

    /// <summary>
    ///     Shows these missions in place of the last ones.
    /// </summary>
    public void Update(IReadOnlyList<KsRaidMissionLines> missions)
    {
        _rowsBox.RemoveAllChildren();
        _rows.Clear();
        _emptyNotice.Visible = missions.Count == 0;

        foreach (var lines in missions)
        {
            var row = BuildRow(lines);
            _rows.Add(row);
            _rowsBox.AddChild(row);
        }
    }

    private static KsTguiImageButton BuildRow(KsRaidMissionLines lines)
    {
        var row = new KsTguiImageButton
        {
            Fluid = true,
            ImageSize = 32f,
            ImagePrototype = lines.Subject,
            Color = KsTguiColor.Transparent,
            MouseFilter = Control.MouseFilterMode.Ignore,
            Disabled = lines.Claimed,
        };

        var text = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            VerticalAlignment = Control.VAlignment.Center,
            MouseFilter = Control.MouseFilterMode.Ignore,
        };
        text.AddChild(new Label
        {
            Text = lines.Objective,
            ClipText = true,
            MouseFilter = Control.MouseFilterMode.Ignore,
        });

        var detail = lines.Claimed
            ? Loc.GetString("ks-tgui-mission-board-taken", ("name", lines.TakenBy ?? string.Empty))
            : lines.Reward;
        text.AddChild(new Label
        {
            Text = detail,
            ClipText = true,
            FontColorOverride = lines.Claimed ? KsTguiPalettes.Bad : lines.RewardColor ?? KsTguiPalettes.Good,
            MouseFilter = Control.MouseFilterMode.Ignore,
        });
        row.Content = text;
        return row;
    }
}
