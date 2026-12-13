using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Tooltips;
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

    public IReadOnlyList<KsTguiImageButton> Rows => _buttons;
    private readonly List<MissionRow> _rows = new();
    private readonly List<KsTguiImageButton> _buttons = new();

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
    ///     Shows these missions in place of the last ones. Rows are kept by mission index and updated in place, so a
    ///         claim by someone else doesn't reset the scroll position or a tooltip being read; only a changed count
    ///         adds or drops rows at the end.
    /// </summary>
    public void Update(IReadOnlyList<KsRaidMissionLines> missions)
    {
        _emptyNotice.Visible = missions.Count == 0;

        for (var index = 0; index < missions.Count; index++)
        {
            if (index == _rows.Count)
            {
                var row = new MissionRow();
                _rows.Add(row);
                _buttons.Add(row.Button);
                _rowsBox.AddChild(row.Button);
            }

            var lines = missions[index];
            var detail = lines.Claimed ? Loc.GetString("ks-tgui-mission-board-taken", ("name", lines.TakenBy)) : lines.Reward;
            _rows[index].SetLines(lines, detail);
        }

        while (_rows.Count > missions.Count)
        {
            var last = _rows[^1];
            _rowsBox.RemoveChild(last.Button);
            _rows.RemoveAt(_rows.Count - 1);
            _buttons.RemoveAt(_buttons.Count - 1);
        }
    }

    /// <summary>
    ///     One mission's button and the two lines in it.
    /// </summary>
    private sealed class MissionRow
    {
        private readonly KsTguiEllipsisLabel _objectiveLabel;
        private readonly KsTguiEllipsisLabel _detailLabel;
        private string _tooltipText = string.Empty;

        public readonly KsTguiImageButton Button;

        public MissionRow()
        {
            Button = new KsTguiImageButton
            {
                Fluid = true,
                ImageSize = 32f,
                Color = KsTguiColor.Transparent,
            };

            var text = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                HorizontalExpand = true,
                VerticalAlignment = Control.VAlignment.Center,
                MouseFilter = Control.MouseFilterMode.Ignore,
            };
            _objectiveLabel = new KsTguiEllipsisLabel { HorizontalExpand = true, MouseFilter = Control.MouseFilterMode.Ignore };
            _detailLabel = new KsTguiEllipsisLabel { HorizontalExpand = true, MouseFilter = Control.MouseFilterMode.Ignore };
            text.AddChild(_objectiveLabel);
            text.AddChild(_detailLabel);
            Button.Content = text;

            // A text cut short by a narrow window or a long translation is read in full here.
            Button.TooltipSupplier = _ => KsTguiTooltip.Create(_tooltipText);
        }

        public void SetLines(KsRaidMissionLines lines, string detail)
        {
            Button.ImagePrototype = lines.Subject;
            Button.Disabled = lines.Claimed;

            _objectiveLabel.FullText = lines.Objective;
            _detailLabel.FullText = detail;
            _detailLabel.FontColorOverride = lines.Claimed ? KsTguiPalettes.Bad : lines.RewardColor ?? KsTguiPalettes.Good;
            _tooltipText = lines.Objective + "\n" + detail;
        }
    }
}
