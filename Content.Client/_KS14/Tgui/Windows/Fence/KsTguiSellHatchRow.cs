using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Tooltips;
using System.Numerics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Tgui.Windows.Fence;

/// <summary>
///     One item of <see cref="KsTguiSellHatchWindow"/>: tgui's fluid ImageButton as the vendor's rows, with the item's
///         live sprite, a tick box, the name, where it is, what it fetches, and its own Sell button. Pressing the row
///         ticks it. Kept across rebuilds for as long as the item is listed, so the tick and the scroll stay put.
/// </summary>
public sealed class KsTguiSellHatchRow : KsTguiImageButton
{
    /// <summary>
    ///     Each level of nesting moves a row this far in.
    /// </summary>
    private const float IndentStep = 12f;

    /// <summary>
    ///     The space between the name and where the item is, beyond the row's own separation.
    /// </summary>
    private const float NameGap = 6f;

    private readonly KsTguiIcon _tick;
    private readonly KsTguiEllipsisLabel _nameLabel;
    private readonly KsTguiEllipsisLabel _whereLabel;
    private readonly KsTguiEllipsisLabel _priceLabel;
    private string? _tooltipNote;
    private string? _bountyNote;
    private bool _checked;
    private bool _covered;

    public readonly EntityUid Uid;

    /// <summary>
    ///     Sells this item alone.
    /// </summary>
    public readonly KsTguiButton SellButton;

    public KsTguiSellHatchRowModel? RowModel { get; private set; }

    /// <summary>
    ///     The player ticked or unticked the row.
    /// </summary>
    public event Action<KsTguiSellHatchRow, bool>? CheckedChanged;

    public KsTguiSellHatchRow(EntityUid uid)
    {
        Uid = uid;
        ImageEntity = uid;
        Fluid = true;
        ImageSize = 32f;
        Color = KsTguiColor.Transparent;

        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 6,
            MouseFilter = MouseFilterMode.Ignore,
        };

        _tick = new KsTguiIcon
        {
            Regular = true,
            Glyph = KsTguiIcons.SquareO,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };
        row.AddChild(_tick);

        // The name takes what the other columns leave and is the first thing cut short; the tooltip has it in full.
        _nameLabel = new KsTguiEllipsisLabel
        {
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };
        row.AddChild(_nameLabel);

        // Where and price are columns: the list gives every row the same widths (KsTguiSellHatchRowList).
        _whereLabel = new KsTguiEllipsisLabel
        {
            Margin = new Thickness(NameGap, 0f, 0f, 0f),
            FontColorOverride = KsTguiPalettes.Label,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };
        row.AddChild(_whereLabel);

        _priceLabel = new KsTguiEllipsisLabel
        {
            Align = Label.AlignMode.Right,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };
        row.AddChild(_priceLabel);

        Content = row;

        SellButton = new KsTguiButton
        {
            Icon = KsTguiIcons.Coins,
            Text = Loc.GetString("ks-tgui-fence-hatch-sell-one"),
            VerticalAlignment = VAlignment.Center,
        };
        Buttons = SellButton;

        OnPressed += _ => Press();
        TooltipSupplier = _ => KsTguiTooltip.Create(BuildTooltip());
    }

    /// <summary>
    ///     Ticked by the player, or carried along by a ticked row above it.
    /// </summary>
    public bool Checked => _checked;

    /// <summary>
    ///     Ticked because a ticked row above takes it along; the row's own tick can't change then.
    /// </summary>
    public bool Covered => _covered;

    public string NameText => _nameLabel.FullText;

    public string WhereText => _whereLabel.FullText;

    public string PriceText => _priceLabel.FullText;

    public KsTguiEllipsisLabel NameLabel => _nameLabel;

    public KsTguiEllipsisLabel WhereLabel => _whereLabel;

    public KsTguiEllipsisLabel PriceLabel => _priceLabel;

    /// <summary>
    ///     Gives the where and price columns their widths, the same in every row so they line up down the list.
    /// </summary>
    public void SetColumnWidths(float whereWidth, float priceWidth)
    {
        if (!MathHelper.CloseTo(_whereLabel.SetWidth, whereWidth))
            _whereLabel.SetWidth = whereWidth;

        if (!MathHelper.CloseTo(_priceLabel.SetWidth, priceWidth))
            _priceLabel.SetWidth = priceWidth;
    }

    /// <summary>
    ///     How wide the row must be, margin included, to give the name <paramref name="nameWidth"/>.
    /// </summary>
    public float NeededWidth(float nameWidth)
    {
        Measure(Vector2Helpers.Infinity);
        return DesiredSize.X + nameWidth;
    }

    /// <summary>
    ///     What a press does: ticks or unticks the row, unless a ticked row above already takes it.
    /// </summary>
    public void Press()
    {
        if (_covered)
            return;

        CheckedChanged?.Invoke(this, !_checked);
    }

    public void SetModel(KsTguiSellHatchRowModel rowModel, string? closedReason)
    {
        RowModel = rowModel;
        Margin = new Thickness(rowModel.Indent * IndentStep, 0f, 0f, 0f);
        _nameLabel.FullText = rowModel.Name;
        _whereLabel.FullText = rowModel.Where;
        SetPrice(rowModel);

        SellButton.Disabled = closedReason != null;
        SellButton.ToolTip = closedReason;
        _tooltipNote = rowModel.DropsContents ? Loc.GetString("ks-tgui-fence-hatch-drops-contents") : null;
    }

    /// <summary>
    ///     The price, with the board's bonus as a highlighted suffix when something in the row is wanted.
    /// </summary>
    private void SetPrice(KsTguiSellHatchRowModel rowModel)
    {
        _priceLabel.FontColorOverride = null;
        _bountyNote = null;
        if (rowModel.Scrip is not { } scrip)
        {
            _priceLabel.FullText = string.Empty;
            return;
        }

        var currency = Loc.GetString("ks-extraction-fence-currency", ("amount", scrip));
        if (rowModel.BountyScrip is not { } bonus)
        {
            _priceLabel.FullText = Loc.GetString("ks-tgui-fence-hatch-price", ("scrip", scrip), ("currency", currency));
            return;
        }

        _priceLabel.FullText = Loc.GetString("ks-tgui-fence-hatch-price-wanted", ("scrip", scrip), ("currency", currency), ("bonus", bonus));
        _priceLabel.FontColorOverride = rowModel.BountyColor ?? KsTguiPalettes.Good;
        _bountyNote = Loc.GetString("ks-tgui-fence-hatch-wanted-tooltip");
    }

    /// <summary>
    ///     Shows the tick: <paramref name="covered"/> is ticked by a row above, which can't be unticked from here.
    /// </summary>
    public void SetChecked(bool isChecked, bool covered)
    {
        _checked = isChecked || covered;
        _tick.Glyph = _checked ? KsTguiIcons.CheckSquareO : KsTguiIcons.SquareO;
        _covered = covered;
        Selected = _checked;
    }

    private Control BuildTooltip()
    {
        var message = new FormattedMessage();
        message.PushTag(new MarkupNode("bold", null, null));
        message.AddText(NameText);
        message.Pop();

        if (!string.IsNullOrEmpty(WhereText))
        {
            message.PushNewline();
            message.PushColor(KsTguiPalettes.Label);
            message.AddText(WhereText);
            message.Pop();
        }

        if (_covered && RowModel?.ParentName is { } parentName)
        {
            message.PushNewline();
            message.PushColor(KsTguiPalettes.Label);
            message.AddText(Loc.GetString("ks-tgui-fence-hatch-goes-with", ("container", parentName)));
            message.Pop();
        }

        if (_tooltipNote != null)
        {
            message.PushNewline();
            message.AddText(_tooltipNote);
        }

        if (_bountyNote != null)
        {
            message.PushNewline();
            message.PushColor(RowModel?.BountyColor ?? KsTguiPalettes.Good);
            message.AddText(_bountyNote);
            message.Pop();
        }

        var label = new RichTextLabel();
        label.SetMessage(message);
        return label;
    }
}
