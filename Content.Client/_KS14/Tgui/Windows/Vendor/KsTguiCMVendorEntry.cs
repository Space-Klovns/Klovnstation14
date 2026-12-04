using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Tooltips;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Tgui.Windows.Vendor;

/// <summary>
///     Whether a vendor section asks the player to take an entry, or suggests it.
/// </summary>
public enum KsTguiCMVendorEntryEmphasis : byte
{
    None,
    Recommended,
    Mandatory,
}

/// <summary>
///     One entry of <see cref="KsTguiCMVendorWindow"/>: tgui's fluid ImageButton as <c>Vending.tsx</c>'s list view builds it,
///         a 32px sprite, the name (a star before a recommended one) and the price or stock at the right. The tooltip has
///         the name, the description and, while it can't be taken, why.
/// </summary>
public sealed class KsTguiCMVendorEntry : KsTguiImageButton
{
    private readonly Label _priceLabel;
    private readonly KsTguiCMVendorEntryEmphasis _emphasis;
    private readonly string _description;
    private string? _unavailableReason;

    /// <summary>
    ///     The name as shown, which the search matches.
    /// </summary>
    public readonly string DisplayName;

    public KsTguiCMVendorEntry(EntProtoId prototypeId, string displayName, string description, KsTguiCMVendorEntryEmphasis emphasis)
    {
        DisplayName = displayName;
        _description = description;
        _emphasis = emphasis;

        ImagePrototype = prototypeId;
        Fluid = true;
        ImageSize = 32f;

        var row = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 6,
            MouseFilter = MouseFilterMode.Ignore,
        };

        if (emphasis == KsTguiCMVendorEntryEmphasis.Recommended)
        {
            row.AddChild(new KsTguiIcon
            {
                Glyph = KsTguiIcons.Star,
                IconColor = KsTguiColors.Shade(KsTguiColor.Yellow, 0f),
                VerticalAlignment = VAlignment.Center,
                MouseFilter = MouseFilterMode.Ignore,
            });
        }

        row.AddChild(new Label
        {
            Text = displayName,
            ClipText = true,
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        });

        _priceLabel = new Label
        {
            Align = Label.AlignMode.Right,
            MinWidth = 60f, // width={5}, so prices line up down the list
            VerticalAlignment = VAlignment.Center,
            MouseFilter = MouseFilterMode.Ignore,
        };
        row.AddChild(_priceLabel);

        Content = row;
        TooltipSupplier = _ => KsTguiTooltip.Create(BuildTooltip());
    }

    /// <summary>
    ///     The price or stock text at the right (none for null), and whether and why the entry can't be taken now.
    /// </summary>
    /// <summary>
    ///     The price label's text, or null while it is hidden.
    /// </summary>
    public string? PriceText => _priceLabel.Visible ? _priceLabel.Text : null;

    public void SetState(string? priceText, Color priceColor, string? unavailableReason)
    {
        _priceLabel.Text = priceText;
        _priceLabel.Visible = priceText != null;
        _priceLabel.FontColorOverride = priceColor;
        _unavailableReason = unavailableReason;
        Disabled = unavailableReason != null;
    }

    private Control BuildTooltip()
    {
        var message = new FormattedMessage();
        message.PushTag(new MarkupNode("bold", null, null));
        message.AddText(DisplayName);
        message.Pop();

        var emphasis = _emphasis switch
        {
            KsTguiCMVendorEntryEmphasis.Mandatory => (Text: Loc.GetString("ks-tgui-cm-vendor-mandatory"), Color: KsTguiPalettes.Average),
            KsTguiCMVendorEntryEmphasis.Recommended => (Text: Loc.GetString("ks-tgui-cm-vendor-recommended"), Color: KsTguiPalettes.Good),
            _ => (Text: (string?)null, Color: KsTguiPalettes.Label),
        };
        if (emphasis.Text != null)
        {
            message.PushNewline();
            message.PushColor(emphasis.Color);
            message.AddText(emphasis.Text);
            message.Pop();
        }

        if (!string.IsNullOrWhiteSpace(_description))
        {
            message.PushNewline();
            message.AddText(_description);
        }

        if (_unavailableReason != null)
        {
            message.PushNewline();
            message.PushColor(KsTguiPalettes.Bad);
            message.AddText(_unavailableReason);
            message.Pop();
        }

        var label = new RichTextLabel();
        label.SetMessage(message);
        return label;
    }
}
