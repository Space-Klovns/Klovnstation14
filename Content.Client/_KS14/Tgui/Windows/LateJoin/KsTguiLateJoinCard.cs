using System.Linq;
using Content.Client.Stylesheets.Fonts;
using Content.Shared.Roles;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using static Robust.Client.UserInterface.Controls.BoxContainer;

namespace Content.Client._KS14.Tgui.Windows.LateJoin;

/// <summary>
///     A department's card in the late join window: its name and open slots over a row per job, in the department's colour or
///         in Baron's look.
/// </summary>
public sealed class KsTguiLateJoinCard : PanelContainer
{
    private static readonly ProtoId<DepartmentPrototype> CommandDepartment = "Command";

    /// <summary>
    ///     tgui's department colours, sampled from its late join screen, by department prototype id. Specific is SS14's
    ///         catch-all, which is tgui's "No Department".
    /// </summary>
    private static readonly Dictionary<string, Color> DepartmentColors = new()
    {
        ["Command"] = Color.FromHex("#FCD203"),
        ["Security"] = Color.FromHex("#D92626"),
        ["Engineering"] = Color.FromHex("#F26C0D"),
        ["Medical"] = Color.FromHex("#00B3B3"),
        ["Science"] = Color.FromHex("#B333CC"),
        ["Cargo"] = Color.FromHex("#A96A3C"),
        ["Civilian"] = Color.FromHex("#1FAD4E"),
        ["Silicon"] = Color.FromHex("#D9268E"),
        ["Specific"] = Color.FromHex("#9689DB"),
    };

    /// <summary>
    ///     The card colour of a department and the colour of the text on it: black on tgui's bright colours.
    /// </summary>
    public static (Color Card, Color Text) DepartmentLook(DepartmentPrototype department)
    {
        if (DepartmentColors.TryGetValue(department.ID, out var known))
            return (known, Color.Black);

        // Another department: its own colour, with whichever of black and white reads better on it.
        var card = department.Color;
        var luminance = 0.2126f * card.R + 0.7152f * card.G + 0.0722f * card.B;
        return (card, luminance > 0.5f ? Color.Black : Color.White);
    }

    /// <summary>
    ///     How the cards look under Baron: Baron's dark translucent panel, with the department's colour only as an accent
    ///         (the card's border, the title's underline and a bar beside each job), as tgui's solid colours would clash with
    ///         Baron's grain.
    /// </summary>
    public static readonly Color BaronCardBackground = Color.FromHex("#1B1B1E").WithAlpha(0.55f);
    public static readonly Color BaronTitleBackground = Color.FromHex("#141416").WithAlpha(0.8f);
    public static readonly Color BaronTitleText = Color.FromHex("#E6E8EA");
    public static readonly Color BaronSlotsText = Color.FromHex("#A9B0B6");

    private readonly KsTguiFonts _fonts;
    private readonly bool _baron;
    private readonly bool _isCommand;
    private readonly Color _color;
    private readonly Color _textColor;
    private readonly Label _slotsLabel;
    private readonly BoxContainer _list = new()
    {
        Orientation = LayoutOrientation.Vertical,
        SeparationOverride = 4,
        Margin = new Thickness(6f, 6f, 6f, 6f),
    };
    private readonly List<KsTguiJobEntry> _entries = new();

    /// <param name="baron">Whether the card takes Baron's look instead of tgui's.</param>
    public KsTguiLateJoinCard(DepartmentPrototype department, KsTguiFonts fonts, bool baron)
    {
        _fonts = fonts;
        _baron = baron;
        _isCommand = department.ID == CommandDepartment.Id;
        (_color, _textColor) = DepartmentLook(department);

        _slotsLabel = new Label
        {
            FontOverride = fonts.GetFont(13),
            FontColorOverride = baron ? BaronSlotsText : _textColor,
            VerticalAlignment = VAlignment.Center,
        };

        PanelOverride = baron
            ? new StyleBoxFlat
            {
                BackgroundColor = BaronCardBackground,
                BorderColor = Darken(_color, 40f),
                BorderThickness = new Thickness(1f),
            }
            : new StyleBoxFlat { BackgroundColor = _color };

        var name = Loc.GetString(department.Name);
        ToolTip = Loc.GetString("late-join-gui-jobs-amount-in-department-tooltip", ("departmentName", name));

        var box = new BoxContainer { Orientation = LayoutOrientation.Vertical };
        box.AddChild(MakeTitle(name));
        box.AddChild(_list);
        AddChild(box);
    }

    private PanelContainer MakeTitle(string name)
    {
        var row = new BoxContainer { Orientation = LayoutOrientation.Horizontal };
        row.AddChild(new Label
        {
            Text = name,
            FontOverride = _fonts.GetFont(15, FontKind.Bold),
            FontColorOverride = _baron ? BaronTitleText : _textColor,
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            ClipText = true,
        });
        row.AddChild(_slotsLabel);

        var title = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = _baron ? BaronTitleBackground : _color,
                BorderColor = _baron ? _color : Darken(_color, 50f),
                BorderThickness = new Thickness(0f, 0f, 0f, 2f),
                ContentMarginLeftOverride = 6f,
                ContentMarginRightOverride = 6f,
                ContentMarginTopOverride = 4f,
                ContentMarginBottomOverride = 4f,
            },
        };
        title.AddChild(row);
        return title;
    }

    /// <summary>
    ///     Adds a job's row, whose slots count in the card's title from then on.
    /// </summary>
    /// <param name="amount">The open slots, null for any number.</param>
    public KsTguiJobEntry AddJob(JobPrototype job, Texture icon, int? amount)
    {
        var entry = new KsTguiJobEntry(job.ID, job.LocalizedName, _color, _textColor, _isCommand, icon, _fonts, _baron);
        entry.SetAmount(amount);
        entry.AmountChanged += RefreshSlots;
        _entries.Add(entry);
        _list.AddChild(entry);
        RefreshSlots();
        return entry;
    }

    private void RefreshSlots()
    {
        _slotsLabel.Text = _entries.Any(entry => entry.Amount == null)
            ? Loc.GetString("ks-tgui-late-join-slots-unlimited")
            : Loc.GetString("ks-tgui-late-join-slots", ("count", _entries.Sum(entry => entry.Amount ?? 0)));
    }

    /// <summary>
    ///     tgui-core's <c>Color.darken</c>: each channel scaled down by the percentage.
    /// </summary>
    public static Color Darken(Color color, float percent)
    {
        var scale = 1f - percent / 100f;
        return new Color(color.R * scale, color.G * scale, color.B * scale, color.A);
    }
}
