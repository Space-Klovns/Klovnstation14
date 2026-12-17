using System.Numerics;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.UserInterface.Controls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Tgui.Windows.Vendor;

/// <summary>
///     The automated (ColMarTech) vendor laid out as tgui's catalogue windows are (<c>Vending.tsx</c>'s list view): the
///         points left in a notice, then one filling, scrolling Section with the search box in its title, holding a nested
///         Section per vendor section and a fluid image row per entry. Built by <c>CMAutomatedVendorBui</c>, which keeps
///         every rule of what may be taken; this only shows it.
/// </summary>
public sealed class KsTguiCMVendorWindow : FancyWindow
{
    private readonly KsTguiNoticeBox _pointsNotice;
    private readonly LineEdit _searchInput;
    private readonly BoxContainer _sectionsBox;
    private readonly KsTguiNoticeBox _noMatchesNotice;
    private readonly List<KsTguiCMVendorSection> _sections = new();

    /// <summary>
    ///     The player pressed the entry at this index of the section at this index.
    /// </summary>
    public event Action<int, int>? OnVend;

    public IReadOnlyList<KsTguiCMVendorSection> Sections => _sections;

    public KsTguiCMVendorWindow()
    {
        Title = Loc.GetString("ks-tgui-cm-vendor-title");
        MinSize = new Vector2(320f, 250f);
        SetSize = new Vector2(450f, 650f);

        var root = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            Margin = new Thickness(6f),
            HorizontalExpand = true,
            VerticalExpand = true,
        };

        _pointsNotice = new KsTguiNoticeBox { NoticeColor = KsTguiNoticeColor.Info, Visible = false };
        root.AddChild(_pointsNotice);

        // As tg's Vending: the Input in the products Section's buttons.
        _searchInput = new LineEdit
        {
            PlaceHolder = Loc.GetString("vending-machine-component-search-filter"),
            MinWidth = 160f,
        };
        _searchInput.OnTextChanged += _ => ApplySearch();

        // Baron's input is taller than tgui's title row and would hang over the first vendor section, so there it gets a
        //      row of its own above the section instead.
        var searchInTitle = KsTguiTheme.ReadEnabled();
        if (!searchInTitle)
        {
            _searchInput.HorizontalExpand = true;
            root.AddChild(_searchInput);
        }

        var stockSection = new KsTguiSection
        {
            Title = Loc.GetString("ks-tgui-cm-vendor-stock"),
            Buttons = searchInTitle ? _searchInput : null,
            Fill = true,
            Scrollable = true,
        };

        var stockBody = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            HorizontalExpand = true,
        };
        _noMatchesNotice = new KsTguiNoticeBox
        {
            Text = Loc.GetString("ks-tgui-cm-vendor-no-matches"),
            NoticeColor = KsTguiNoticeColor.Info,
            Visible = false,
        };
        stockBody.AddChild(_noMatchesNotice);
        _sectionsBox = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = KsTguiSection.Gap,
            HorizontalExpand = true,
        };
        stockBody.AddChild(_sectionsBox);
        stockSection.AddChild(stockBody);
        root.AddChild(stockSection);

        ContentsContainer.AddChild(root);
    }

    /// <summary>
    ///     Adds the next vendor section, titled with its already localised name.
    /// </summary>
    public KsTguiCMVendorSection AddSection(string title)
    {
        var section = new KsTguiCMVendorSection(_sections.Count, title);
        section.OnVend += (sectionIndex, entryIndex) => OnVend?.Invoke(sectionIndex, entryIndex);
        _sections.Add(section);
        _sectionsBox.AddChild(section.Section);
        return section;
    }

    /// <summary>
    ///     The balance notice's text, or null while it is hidden.
    /// </summary>
    public string? BalanceText => _pointsNotice.Visible ? _pointsNotice.Text : null;

    /// <summary>
    ///     Shows the points the player has left, in the vendor's <paramref name="currency"/> where it has one, or hides
    ///         the notice when nothing here costs points.
    /// </summary>
    public void SetPoints(int? points, LocId? currency = null)
    {
        _pointsNotice.Visible = points != null;
        if (points is not { } shownPoints)
            return;

        _pointsNotice.Text = currency is { } currencyName
            ? Loc.GetString("ks-tgui-cm-vendor-balance", ("amount", shownPoints), ("currency", Loc.GetString(currencyName, ("amount", shownPoints))))
            : Loc.GetString("ks-cm-vendor-points-remaining", ("points", shownPoints));
    }

    /// <summary>
    ///     Hides every entry whose name doesn't contain the search text, and every section left with none.
    /// </summary>
    public void ApplySearch()
    {
        var search = _searchInput.Text.Trim();
        var anyVisible = false;
        foreach (var section in _sections)
        {
            anyVisible |= section.ApplySearch(search);
        }

        _noMatchesNotice.Visible = !anyVisible && search.Length > 0;
    }
}

/// <summary>
///     One vendor section in <see cref="KsTguiCMVendorWindow"/>: a nested Section with what is still asked of the player
///         (take all, take one, choose n, and the base gear a pick brings) in its title, and a row per entry.
/// </summary>
public sealed class KsTguiCMVendorSection
{
    private readonly int _index;
    private readonly BoxContainer _rows;
    private readonly Label _statusLabel;
    private readonly Label _alsoVendLabel;

    /// <summary>
    ///     One per entry of the vendor's section, in its order. Null where the entry's prototype doesn't exist, so indices
    ///         still match the vendor's.
    /// </summary>
    private readonly List<KsTguiCMVendorEntry?> _entries = new();

    public readonly KsTguiSection Section;

    public event Action<int, int>? OnVend;

    public IReadOnlyList<KsTguiCMVendorEntry?> Entries => _entries;

    public KsTguiCMVendorSection(int index, string title)
    {
        _index = index;

        _statusLabel = new Label { Visible = false, VerticalAlignment = Control.VAlignment.Center };
        _alsoVendLabel = new Label
        {
            Text = Loc.GetString("ks-tgui-cm-vendor-also-vend"),
            FontColorOverride = KsTguiPalettes.Label,
            Visible = false,
            VerticalAlignment = Control.VAlignment.Center,
        };
        var status = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 6 };
        status.AddChild(_alsoVendLabel);
        status.AddChild(_statusLabel);

        _rows = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2, // KsTguiList's 2px between rows
            HorizontalExpand = true,
        };

        Section = new KsTguiSection { Title = title, Buttons = status };
        Section.AddChild(_rows);
    }

    /// <summary>
    ///     Adds the next entry. Pass null for an entry whose prototype doesn't exist, which keeps its place and isn't shown.
    /// </summary>
    public void AddEntry(KsTguiCMVendorEntry? entry)
    {
        var entryIndex = _entries.Count;
        _entries.Add(entry);
        if (entry == null)
            return;

        entry.OnPressed += _ => OnVend?.Invoke(_index, entryIndex);
        _rows.AddChild(entry);
    }

    /// <summary>
    ///     What the section still asks of the player, in the given colour, or null for nothing.
    /// </summary>
    public void SetStatus(string? status, Color color, bool alsoVendPending)
    {
        _statusLabel.Visible = status != null;
        _statusLabel.Text = status;
        _statusLabel.FontColorOverride = color;
        _alsoVendLabel.Visible = alsoVendPending;
    }

    /// <summary>
    ///     Shows the entries whose name contains <paramref name="search"/>, all of them when it is empty. Returns whether
    ///         any is shown, and hides the section when none is.
    /// </summary>
    public bool ApplySearch(string search)
    {
        var anyVisible = false;
        foreach (var entry in _entries)
        {
            if (entry == null)
                continue;

            entry.Visible = search.Length == 0 || entry.DisplayName.Contains(search, StringComparison.CurrentCultureIgnoreCase);
            anyVisible |= entry.Visible;
        }

        Section.Visible = anyVisible || search.Length == 0;
        return anyVisible;
    }
}
