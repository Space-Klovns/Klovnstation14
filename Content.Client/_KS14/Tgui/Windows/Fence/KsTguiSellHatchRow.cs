using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Tooltips;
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

    private readonly KsTguiIcon _tick;
    private readonly Label _nameLabel;
    private readonly Label _whereLabel;
    private readonly Label _priceLabel;
    private string? _tooltipNote;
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

        _nameLabel = new Label
        {
            ClipText = true,
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };
        row.AddChild(_nameLabel);

        _whereLabel = new Label
        {
            ClipText = true,
            MinWidth = 90f,
            MaxWidth = 130f,
            FontColorOverride = KsTguiPalettes.Label,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };
        row.AddChild(_whereLabel);

        _priceLabel = new Label
        {
            Align = Label.AlignMode.Right,
            MinWidth = 60f, // width={5}, so prices line up down the list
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

    public string NameText => _nameLabel.Text ?? string.Empty;

    public string WhereText => _whereLabel.Text ?? string.Empty;

    public string PriceText => _priceLabel.Text ?? string.Empty;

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
        _nameLabel.Text = rowModel.Name;
        _whereLabel.Text = rowModel.Where;
        _priceLabel.Text = rowModel.Scrip is { } scrip
            ? Loc.GetString("ks-tgui-fence-hatch-price", ("scrip", scrip), ("currency", Loc.GetString("ks-extraction-fence-currency", ("amount", scrip))))
            : null;

        SellButton.Disabled = closedReason != null;
        SellButton.ToolTip = closedReason;
        _tooltipNote = rowModel.DropsContents ? Loc.GetString("ks-tgui-fence-hatch-drops-contents") : null;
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

        var label = new RichTextLabel();
        label.SetMessage(message);
        return label;
    }
}
