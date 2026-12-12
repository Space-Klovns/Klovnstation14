using System.Linq;
using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Tgui.Windows.Fence;

/// <summary>
///     The fence's sell hatch, laid out as tgui's status + list windows: a notice, a status Section with the scrip and
///         the totals, then one filling, scrolling Section listing what the player carries that sells, with All and
///         Sell selected in its title. Sell selected asks first (a second press, naming how many items go), and any
///         change to the selection puts it back, so a press armed for one item never sells a list ticked since. Only shows and picks: the bound user interface builds the model and sends
///         the sale. Rows are kept by item across rebuilds, so ticks and scroll survive them. Never narrower than the
///         title buttons and a readable item name need in the current language and theme, and as tall as its contents
///         up to <see cref="MaxDefaultHeight"/> until the player resizes it.
/// </summary>
public sealed class KsTguiSellHatchWindow : FancyWindow
{
    /// <summary>
    ///     tg's catalogue-ish 460, widened for Russian; the window grows past it when its contents need more.
    /// </summary>
    private const float DefaultWidth = 480f;

    /// <summary>
    ///     The window follows its contents' height up to this, then the list scrolls.
    /// </summary>
    public const float MaxDefaultHeight = 560f;

    /// <summary>
    ///     The least room an item's name keeps before the window grows wider: about a dozen letters in either theme.
    /// </summary>
    public const float MinimumNameWidth = 120f;

    private static readonly Vector2 BaseMinSize = new(360f, 200f);

    private readonly BoxContainer _root;
    private readonly KsTguiSection _listSection;
    private readonly KsTguiNoticeBox _closedNotice;
    private readonly KsTguiLabeledListItem _balanceItem;
    private readonly KsTguiAnimatedNumber _balanceNumber;
    private readonly KsTguiLabeledListItem _selectedItem;
    private readonly KsTguiLabeledListItem _everythingItem;
    private readonly KsTguiCheckboxButton _selectAllButton;
    private readonly KsTguiConfirmButton _sellSelectedButton;
    private readonly KsTguiNoticeBox _emptyNotice;
    private readonly KsTguiSellHatchRowList _rowsBox;
    private readonly Label _hiddenLabel;

    private readonly Dictionary<EntityUid, KsTguiSellHatchRow> _rowsByUid = new();
    private readonly List<KsTguiSellHatchRow> _rows = new();
    private readonly HashSet<EntityUid> _ticked = new();
    private KsTguiSellHatchModel _model = new([], 0, null, null);
    private bool _rebuildPending;
    private bool _fitPending = true;
    private bool _followContentHeight = true;
    private float? _fittedHeight;
    private bool _fittedOnce;

    /// <summary>
    ///     What the armed Sell selected would sell, as uids sent; a selection that no longer matches puts it back.
    /// </summary>
    private List<EntityUid> _armedSale = new();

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

    public KsTguiConfirmButton SellSelectedButton => _sellSelectedButton;

    public KsTguiCheckboxButton SelectAllButton => _selectAllButton;

    public KsTguiSection ListSection => _listSection;

    public bool ClosedNoticeShown => _closedNotice.Visible;

    public bool EmptyNoticeShown => _emptyNotice.Visible;

    public string? SelectedText => _selectedItem.Text;

    public string? EverythingText => _everythingItem.Text;

    public string? HiddenText => _hiddenLabel.Visible ? _hiddenLabel.Text : null;

    public KsTguiSellHatchWindow()
    {
        MinSize = BaseMinSize;
        SetSize = new Vector2(DefaultWidth, MaxDefaultHeight);
        // Unseen until the first fit, or its first frame shows at the full default height. See FitToContents.
        Modulate = Color.Transparent;

        var root = _root = new BoxContainer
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
        _sellSelectedButton = new KsTguiConfirmButton
        {
            Icon = KsTguiIcons.Coins,
            Text = Loc.GetString("ks-tgui-fence-hatch-sell-selected"),
            ConfirmIcon = KsTguiIcons.Check,
        };
        _sellSelectedButton.OnPressed += _ => OnSellSelectedPressed();
        _sellSelectedButton.Confirmed += SellSelected;
        // Apart in both themes: tgui's own 2px button margin is not in Baron's.
        var actions = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 4 };
        actions.AddChild(_selectAllButton);
        actions.AddChild(_sellSelectedButton);

        var listSection = _listSection = new KsTguiSection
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
        _rowsBox = new KsTguiSellHatchRowList();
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

        if (_fitPending)
            FitToContents();

        if (!_rebuildPending)
            return;

        _rebuildPending = false;
        OnRebuildRequested?.Invoke();
    }

    protected override void Resized()
    {
        base.Resized();
        _fitPending = true;
    }

    protected override void StylePropertiesChanged()
    {
        base.StylePropertiesChanged();
        _fitPending = true;
    }

    /// <summary>
    ///     Sizes the window from its laid-out contents: the minimum width is what the list's title row and every row with
    ///         <see cref="MinimumNameWidth"/> for its name need, and the height follows the contents up to
    ///         <see cref="MaxDefaultHeight"/> until the player resizes the window. Runs again until nothing changes, since
    ///         each change is only laid out on the next frame.
    /// </summary>
    private void FitToContents()
    {
        if (_root.Size.X <= 0f)
            return;

        // A height the player dragged to is theirs from then on.
        if (_fittedHeight is { } fittedHeight && !MathHelper.CloseTo(SetSize.Y, fittedHeight))
            _followContentHeight = false;

        var rootMargin = new Vector2(_root.Margin.SumHorizontal, _root.Margin.SumVertical);
        var frame = Size - _root.Size - rootMargin; // title bar and borders

        var shortfall = _listSection.TitleShortfall;
        foreach (var row in _rows)
        {
            if (row.Size.X > 0f)
                shortfall = MathF.Max(shortfall, row.NeededWidth(MinimumNameWidth) - row.Size.X - row.Margin.SumHorizontal);
        }

        var minWidth = MathF.Ceiling(MathF.Max(BaseMinSize.X, Size.X + shortfall));
        var width = MathF.Max(SetSize.X, minWidth);

        var height = SetSize.Y;
        if (_followContentHeight)
        {
            _root.Measure(new Vector2(_root.Size.X + rootMargin.X, float.PositiveInfinity));
            height = Math.Clamp(MathF.Ceiling(frame.Y + _root.DesiredSize.Y), BaseMinSize.Y, MaxDefaultHeight);
        }

        MinSize = new Vector2(minWidth, BaseMinSize.Y);
        var size = new Vector2(width, height);
        _fitPending = !MathHelper.CloseTo(SetSize.X, width) || !MathHelper.CloseTo(SetSize.Y, height);
        if (_fitPending)
            SetSize = size;

        _fittedHeight = height;

        // Fitting runs in the frame update, before this frame's layout and drawing, so the first frame seen is the
        //  fitted size.
        if (!_fittedOnce)
        {
            _fittedOnce = true;
            Modulate = Color.White;
        }
    }

    /// <summary>
    ///     Whether the window has been fitted to its contents yet, and so is shown.
    /// </summary>
    public bool Fitted => _fittedOnce;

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
        _fitPending = true;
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
    ///     The rows the player ticked, and those a ticked row above takes along (<paramref name="covered"/>).
    /// </summary>
    private List<KsTguiSellHatchRowModel> SelectedRows(HashSet<EntityUid> covered)
    {
        var selected = new List<KsTguiSellHatchRowModel>();
        foreach (var rowModel in _model.Rows)
        {
            if (_ticked.Contains(rowModel.Uid) || covered.Contains(rowModel.Uid))
                selected.Add(rowModel);
        }

        return selected;
    }

    private void RefreshSelection()
    {
        var covered = _model.CoveredBy(_ticked);
        foreach (var row in _rows)
        {
            row.SetChecked(_ticked.Contains(row.Uid), covered.Contains(row.Uid));
        }

        var selected = SelectedRows(covered);
        var selectedSummary = Summary(selected, out var selectedItemCount);
        _selectedItem.Text = selectedSummary;
        _everythingItem.Text = Summary(_model.Rows, out _);
        _selectAllButton.Checked = _rows.Count > 0 && selected.Count == _rows.Count;

        var shut = _model.SellRate == null;
        var closedReason = shut ? Loc.GetString("ks-extraction-fence-closed") : null;
        _sellSelectedButton.Disabled = shut || selected.Count == 0;
        _sellSelectedButton.ToolTip = closedReason ?? (selected.Count == 0 ? Loc.GetString("ks-tgui-fence-hatch-nothing-selected") : null);
        _sellSelectedButton.ConfirmText = Loc.GetString("ks-tgui-fence-hatch-sell-selected-confirm",
            ("count", selectedItemCount));
        if (_sellSelectedButton.Armed && (_sellSelectedButton.Disabled || !SaleUids().SequenceEqual(_armedSale)))
            _sellSelectedButton.Disarm();
    }

    private string Summary(IReadOnlyCollection<KsTguiSellHatchRowModel> rows, out int itemCount)
    {
        var scrip = _model.ScripFor(rows, out itemCount);
        return Loc.GetString("ks-tgui-fence-hatch-summary",
            ("count", itemCount),
            ("scrip", scrip),
            ("currency", Loc.GetString("ks-extraction-fence-currency", ("amount", scrip))));
    }

    /// <summary>
    ///     The ticked rows that no ticked row above takes along: a bag is sent alone and sells with everything in it, so
    ///         a full bag stays one item of the message, however much loot it holds.
    /// </summary>
    private List<EntityUid> SaleUids()
    {
        var covered = _model.CoveredBy(_ticked);
        var uids = new List<EntityUid>();
        foreach (var rowModel in _model.Rows)
        {
            if (_ticked.Contains(rowModel.Uid) && !covered.Contains(rowModel.Uid))
                uids.Add(rowModel.Uid);
        }

        return uids;
    }

    /// <summary>
    ///     Runs after the button's own press handler: a press that armed it remembers what it was armed for.
    /// </summary>
    private void OnSellSelectedPressed()
    {
        if (_sellSelectedButton.Armed)
            _armedSale = SaleUids();
    }

    /// <summary>
    ///     The confirmed sale: sells what the button was armed for, which <see cref="RefreshSelection"/> keeps equal to
    ///         the selection.
    /// </summary>
    private void SellSelected()
    {
        var uids = SaleUids();
        if (uids.Count == 0)
            return;

        _ticked.Clear();
        RefreshSelection();
        OnSell?.Invoke(uids);
    }
}
