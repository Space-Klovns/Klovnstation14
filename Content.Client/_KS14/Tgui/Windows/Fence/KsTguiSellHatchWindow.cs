using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Tgui.Windows.Fence;

/// <summary>
///     The fence's sell hatch, laid out as tgui's status + list windows: a notice, a status Section with the scrip and
///         the totals, then one filling, scrolling Section listing what the player carries that sells, with Sell
///         selected and Sell all in its title. Only shows and picks: the bound user interface builds the model and sends
///         the sale. Rows are kept by item across rebuilds, so ticks and scroll survive them.
/// </summary>
public sealed class KsTguiSellHatchWindow : FancyWindow
{
    private readonly KsTguiNoticeBox _closedNotice;
    private readonly KsTguiLabeledListItem _balanceItem;
    private readonly KsTguiAnimatedNumber _balanceNumber;
    private readonly KsTguiLabeledListItem _selectedItem;
    private readonly KsTguiLabeledListItem _everythingItem;
    private readonly KsTguiCheckboxButton _selectAllButton;
    private readonly KsTguiButton _sellSelectedButton;
    private readonly KsTguiConfirmButton _sellAllButton;
    private readonly KsTguiNoticeBox _emptyNotice;
    private readonly BoxContainer _rowsBox;
    private readonly Label _hiddenLabel;

    private readonly Dictionary<EntityUid, KsTguiSellHatchRow> _rowsByUid = new();
    private readonly List<KsTguiSellHatchRow> _rows = new();
    private readonly HashSet<EntityUid> _ticked = new();
    private KsTguiSellHatchModel _model = new([], 0, null, null);
    private bool _rebuildPending;

    /// <summary>
    ///     The player asked to sell these items.
    /// </summary>
    public event Action<IReadOnlyList<EntityUid>>? OnSell;

    /// <summary>
    ///     Something the list shows has changed: raised once in the next frame however many changes were marked, so the
    ///         owner builds a new model and passes it to <see cref="Update"/>.
    /// </summary>
    public event Action? OnRebuildRequested;

    public IReadOnlyList<KsTguiSellHatchRow> Rows => _rows;

    public KsTguiButton SellSelectedButton => _sellSelectedButton;

    public KsTguiConfirmButton SellAllButton => _sellAllButton;

    public KsTguiCheckboxButton SelectAllButton => _selectAllButton;

    public bool ClosedNoticeShown => _closedNotice.Visible;

    public bool EmptyNoticeShown => _emptyNotice.Visible;

    public string? SelectedText => _selectedItem.Text;

    public string? EverythingText => _everythingItem.Text;

    public string? HiddenText => _hiddenLabel.Visible ? _hiddenLabel.Text : null;

    public KsTguiSellHatchWindow()
    {
        MinSize = new Vector2(360f, 300f);
        SetSize = new Vector2(480f, 560f); // tg's catalogue-ish 460, widened for Russian

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
            HorizontalExpand = true,
            VerticalExpand = true,
        };

        root.AddChild(new KsTguiNoticeBox { Text = Loc.GetString("ks-tgui-fence-hatch-intro"), NoticeColor = KsTguiNoticeColor.Info });
        _closedNotice = new KsTguiNoticeBox
        {
            Text = Loc.GetString("ks-extraction-fence-closed"),
            NoticeColor = KsTguiNoticeColor.Danger,
            Visible = false,
        };
        root.AddChild(_closedNotice);

        var statusList = new KsTguiLabeledList();
        _balanceItem = statusList.AddItem(Loc.GetString("ks-tgui-fence-hatch-scrip"));
        _balanceNumber = new KsTguiAnimatedNumber { Format = FormatScrip };
        _balanceItem.AddChild(_balanceNumber);
        var totalsTooltip = Loc.GetString("ks-tgui-fence-hatch-totals-tooltip");
        _selectedItem = statusList.AddItem(Loc.GetString("ks-tgui-fence-hatch-selected"));
        _selectedItem.Tooltip = totalsTooltip;
        _everythingItem = statusList.AddItem(Loc.GetString("ks-tgui-fence-hatch-everything"));
        _everythingItem.Tooltip = totalsTooltip;
        var statusSection = new KsTguiSection { Title = Loc.GetString("ks-tgui-fence-hatch-status") };
        statusSection.AddChild(statusList);
        root.AddChild(statusSection);

        _selectAllButton = new KsTguiCheckboxButton
        {
            Text = Loc.GetString("ks-tgui-fence-hatch-select-all"),
            ToolTip = Loc.GetString("ks-tgui-fence-hatch-select-all-tooltip"),
        };
        _selectAllButton.Toggled += SetAllTicked;
        _sellSelectedButton = new KsTguiButton { Icon = KsTguiIcons.Coins, Text = Loc.GetString("ks-tgui-fence-hatch-sell-selected") };
        _sellSelectedButton.OnPressed += _ => SellSelected();
        _sellAllButton = new KsTguiConfirmButton
        {
            Icon = KsTguiIcons.Coins,
            Text = Loc.GetString("ks-tgui-fence-hatch-sell-all"),
            ConfirmText = Loc.GetString("ks-tgui-fence-hatch-sell-all-confirm"),
            ConfirmIcon = KsTguiIcons.Check,
        };
        _sellAllButton.Confirmed += SellAll;
        var actions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
        actions.AddChild(_selectAllButton);
        actions.AddChild(_sellSelectedButton);
        actions.AddChild(_sellAllButton);

        var listSection = new KsTguiSection
        {
            Title = Loc.GetString("ks-tgui-fence-hatch-on-you"),
            Buttons = actions,
            Fill = true,
            Scrollable = true,
        };
        var listBody = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            HorizontalExpand = true,
        };
        _emptyNotice = new KsTguiNoticeBox { Text = Loc.GetString("ks-tgui-fence-hatch-empty"), NoticeColor = KsTguiNoticeColor.Info };
        listBody.AddChild(_emptyNotice);
        _rowsBox = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2, // KsTguiList's 2px between rows
            HorizontalExpand = true,
        };
        listBody.AddChild(_rowsBox);
        _hiddenLabel = new Label { FontColorOverride = KsTguiPalettes.Label, Visible = false };
        listBody.AddChild(_hiddenLabel);
        listSection.AddChild(listBody);
        root.AddChild(listSection);

        ContentsContainer.AddChild(root);
    }

    /// <summary>
    ///     Asks for a rebuild in the next frame. Cheap: call it on every change that might show.
    /// </summary>
    public void MarkDirty()
    {
        _rebuildPending = true;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);

        if (!_rebuildPending)
            return;

        _rebuildPending = false;
        OnRebuildRequested?.Invoke();
    }

    /// <summary>
    ///     Shows the model: rows still listed keep their control and their tick, gone ones go with theirs.
    /// </summary>
    public void Update(KsTguiSellHatchModel model)
    {
        _model = model;
        var closedReason = model.SellRate == null ? Loc.GetString("ks-extraction-fence-closed") : null;

        var listed = new HashSet<EntityUid>(model.Rows.Count);
        _rows.Clear();
        foreach (var rowModel in model.Rows)
        {
            listed.Add(rowModel.Uid);
            if (!_rowsByUid.TryGetValue(rowModel.Uid, out var row))
            {
                row = new KsTguiSellHatchRow(rowModel.Uid);
                row.CheckedChanged += OnRowCheckedChanged;
                row.SellButton.OnPressed += _ => OnSell?.Invoke(new[] { row.Uid });
                _rowsByUid.Add(rowModel.Uid, row);
            }

            row.SetModel(rowModel, closedReason);
            _rows.Add(row);
        }

        var gone = new List<EntityUid>();
        foreach (var uid in _rowsByUid.Keys)
        {
            if (!listed.Contains(uid))
                gone.Add(uid);
        }

        foreach (var uid in gone)
        {
            _rowsByUid[uid].Orphan();
            _rowsByUid.Remove(uid);
            _ticked.Remove(uid);
        }

        // In the model's order, moving only what is out of place.
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (row.Parent == _rowsBox && row.GetPositionInParent() == i)
                continue;

            row.Orphan();
            _rowsBox.AddChild(row);
            row.SetPositionInParent(i);
        }

        _closedNotice.Visible = closedReason != null;
        _emptyNotice.Visible = _rows.Count == 0;
        _hiddenLabel.Visible = model.HiddenCount > 0;
        _hiddenLabel.Text = Loc.GetString("ks-tgui-fence-hatch-hidden", ("count", model.HiddenCount));
        UpdateBalance(model.Balance);
        RefreshSelection();
    }

    private void UpdateBalance(int? balance)
    {
        _balanceItem.Visible = balance != null;
        if (balance is not { } shownBalance)
            return;

        // The first value is placed, later ones ease (the credit landing after a sale).
        _balanceNumber.Value = shownBalance;
    }

    private string FormatScrip(float value)
    {
        var scrip = (int) MathF.Round(value);
        return Loc.GetString("ks-tgui-fence-hatch-price",
            ("scrip", scrip),
            ("currency", Loc.GetString("ks-extraction-fence-currency", ("amount", scrip))));
    }

    private void OnRowCheckedChanged(KsTguiSellHatchRow row, bool isChecked)
    {
        if (isChecked)
            _ticked.Add(row.Uid);
        else
            _ticked.Remove(row.Uid);

        RefreshSelection();
    }

    private void SetAllTicked(bool isChecked)
    {
        _ticked.Clear();
        if (isChecked)
        {
            foreach (var row in _rows)
            {
                _ticked.Add(row.Uid);
            }
        }

        RefreshSelection();
    }

    /// <summary>
    ///     The rows the player ticked, and those a ticked row above takes along.
    /// </summary>
    private List<KsTguiSellHatchRowModel> SelectedRows()
    {
        var selected = new List<KsTguiSellHatchRowModel>();
        foreach (var rowModel in _model.Rows)
        {
            if (_ticked.Contains(rowModel.Uid) || _model.IsCoveredBy(rowModel, _ticked))
                selected.Add(rowModel);
        }

        return selected;
    }

    private void RefreshSelection()
    {
        foreach (var row in _rows)
        {
            if (row.RowModel is { } rowModel)
                row.SetChecked(_ticked.Contains(row.Uid), _model.IsCoveredBy(rowModel, _ticked));
        }

        var selected = SelectedRows();
        _selectedItem.Text = Summary(selected);
        _everythingItem.Text = Summary(_model.Rows);
        _selectAllButton.Checked = _rows.Count > 0 && selected.Count == _rows.Count;

        var shut = _model.SellRate == null;
        var closedReason = shut ? Loc.GetString("ks-extraction-fence-closed") : null;
        _sellSelectedButton.Disabled = shut || selected.Count == 0;
        _sellSelectedButton.ToolTip = closedReason ?? (selected.Count == 0 ? Loc.GetString("ks-tgui-fence-hatch-nothing-selected") : null);
        _sellAllButton.Disabled = shut || _rows.Count == 0;
        _sellAllButton.ToolTip = closedReason;
        if (_sellAllButton.Disabled)
            _sellAllButton.Disarm();
    }

    private string Summary(IReadOnlyCollection<KsTguiSellHatchRowModel> rows)
    {
        var scrip = _model.ScripFor(rows, out var itemCount);
        return Loc.GetString("ks-tgui-fence-hatch-summary",
            ("count", itemCount),
            ("scrip", scrip),
            ("currency", Loc.GetString("ks-extraction-fence-currency", ("amount", scrip))));
    }

    private void SellSelected()
    {
        var selected = SelectedRows();
        if (selected.Count == 0)
            return;

        var uids = new List<EntityUid>(selected.Count);
        foreach (var rowModel in selected)
        {
            uids.Add(rowModel.Uid);
        }

        _ticked.Clear();
        RefreshSelection();
        OnSell?.Invoke(uids);
    }

    private void SellAll()
    {
        var uids = new List<EntityUid>(_model.Rows.Count);
        foreach (var rowModel in _model.Rows)
        {
            uids.Add(rowModel.Uid);
        }

        OnSell?.Invoke(uids);
    }
}
