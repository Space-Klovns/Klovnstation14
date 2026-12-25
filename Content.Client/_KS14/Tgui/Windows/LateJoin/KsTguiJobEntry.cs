using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Stylesheets.Fonts;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Utility;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client._KS14.Tgui.Windows.LateJoin;

/// <summary>
///     One job in a department card: tgui's fluid job button, in the department's colour, with the job's icon, name (bold
///         for command jobs) and open slots. Under Baron, a dark row with a bar in the department's colour instead.
/// </summary>
public sealed class KsTguiJobEntry : ContainerButton
{
    private static readonly Color UnavailableBackground = Color.FromHex("#949494");
    private static readonly Color UnavailableText = Color.FromHex("#616161");

    private static readonly Color BaronNormal = Color.FromHex("#2A2D31").WithAlpha(0.85f);
    private static readonly Color BaronHovered = Color.FromHex("#3A3F45");
    private static readonly Color BaronUnavailable = Color.FromHex("#1E1F22").WithAlpha(0.85f);
    private static readonly Color BaronText = Color.FromHex("#DADDE0");
    private static readonly Color BaronUnavailableText = Color.FromHex("#6B6F73");
    private const float BaronBarWidth = 3f;

    private readonly Color _text;
    private readonly Color _unavailableText;
    private readonly Label _nameLabel;
    private readonly Label _slotsLabel;
    private readonly BoxContainer _row;
    private readonly StyleBoxFlat _normalBox;
    private readonly StyleBoxFlat _hoveredBox;
    private readonly StyleBoxFlat _disabledBox;

    private string? _tooltipText;
    private bool _locked;

    public string JobId { get; }
    public int? Amount { get; private set; }

    public event Action? AmountChanged;

    public KsTguiJobEntry(
        string jobId,
        string jobName,
        Color departmentColor,
        Color textColor,
        bool command,
        Texture? icon,
        KsTguiFonts fonts,
        bool baron = false)
    {
        JobId = jobId;

        if (baron)
        {
            _text = BaronText;
            _unavailableText = BaronUnavailableText;
            _normalBox = MakeBox(BaronNormal, departmentColor);
            _hoveredBox = MakeBox(BaronHovered, departmentColor);
            _disabledBox = MakeBox(BaronUnavailable, KsTguiLateJoinWindow.Darken(departmentColor, 60f));
        }
        else
        {
            _text = textColor;
            _unavailableText = UnavailableText;
            _normalBox = MakeBox(KsTguiLateJoinWindow.Darken(departmentColor, 10f));
            _hoveredBox = MakeBox(departmentColor);
            _disabledBox = MakeBox(UnavailableBackground);
        }

        StyleBoxOverride = _normalBox;
        HorizontalExpand = true;

        _row = new BoxContainer { Orientation = LayoutOrientation.Horizontal };
        if (icon != null)
        {
            _row.AddChild(new TextureRect
            {
                Texture = icon,
                TextureScale = new Vector2(2f, 2f),
                VerticalAlignment = VAlignment.Center,
                Margin = new Thickness(0f, 0f, 4f, 0f),
            });
        }

        _nameLabel = new Label
        {
            Text = jobName,
            FontOverride = fonts.GetFont(13, command ? FontKind.Bold : FontKind.Regular),
            FontColorOverride = _text,
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            ClipText = true,
        };
        _row.AddChild(_nameLabel);

        _slotsLabel = new Label
        {
            FontOverride = fonts.GetFont(13),
            FontColorOverride = _text,
            VerticalAlignment = VAlignment.Center,
        };
        _row.AddChild(_slotsLabel);
        AddChild(_row);

        TooltipSupplier = _ => _tooltipText == null ? null : MakeTooltip(_tooltipText);
    }

    /// <param name="bar">Baron's bar on the left, in the department's colour; none under tgui.</param>
    private static StyleBoxFlat MakeBox(Color color, Color? bar = null)
    {
        return new StyleBoxFlat
        {
            BackgroundColor = color,
            BorderColor = bar ?? default,
            BorderThickness = bar == null ? default : new Thickness(BaronBarWidth, 0f, 0f, 0f),
            ContentMarginLeftOverride = bar == null ? 6f : 6f + BaronBarWidth,
            ContentMarginRightOverride = 6f,
            ContentMarginTopOverride = 3f,
            ContentMarginBottomOverride = 3f,
        };
    }

    private static Control MakeTooltip(string text)
    {
        var tooltip = new Tooltip();
        tooltip.SetMessage(FormattedMessage.FromUnformatted(text));
        return tooltip;
    }

    public void SetAmount(int? amount)
    {
        Amount = amount;
        _slotsLabel.Text = amount?.ToString() ?? Loc.GetString("ks-tgui-late-join-unlimited");
        RefreshAvailability();
        AmountChanged?.Invoke();
    }

    public void SetDescription(string description)
    {
        _tooltipText = description;
    }

    /// <summary>
    ///     The job can't be taken by this player; the reason shows as its tooltip.
    /// </summary>
    public void Lock(FormattedMessage reason)
    {
        _locked = true;
        _tooltipText = reason.IsEmpty ? null : reason.ToString();

        _row.AddChild(new KsTguiIcon
        {
            Glyph = KsTguiIcons.Lock,
            IconColor = _unavailableText,
            VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(4f, 0f, 0f, 0f),
        });

        RefreshAvailability();
    }

    private void RefreshAvailability()
    {
        Disabled = _locked || Amount == 0;
    }

    protected override void DrawModeChanged()
    {
        base.DrawModeChanged();

        // The base constructor calls this before the fields exist.
        if (_nameLabel == null)
            return;

        StyleBoxOverride = DrawMode switch
        {
            DrawModeEnum.Disabled => _disabledBox,
            DrawModeEnum.Hover or DrawModeEnum.Pressed => _hoveredBox,
            _ => _normalBox,
        };

        var text = DrawMode == DrawModeEnum.Disabled ? _unavailableText : _text;
        _nameLabel.FontColorOverride = text;
        _slotsLabel.FontColorOverride = text;
    }
}
