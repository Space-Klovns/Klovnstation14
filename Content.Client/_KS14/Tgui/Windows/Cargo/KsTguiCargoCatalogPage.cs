using System.Linq;
using Content.Client._KS14.Tgui.Controls;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Tgui.Windows.Cargo;

/// <summary>
///     The cargo console's catalog page, after tgui's CargoCatalog: a search and the categories beside the products the
///         console may order.
/// </summary>
public sealed class KsTguiCargoCatalogPage : BoxContainer
{
    private readonly EntityUid _console;
    private readonly IEntityManager _entityManager;
    private readonly IPrototypeManager _prototypeManager;
    private readonly SpriteSystem _spriteSystem;

    // tg's CargoCatalog puts a SearchBar here: the magnifier, then the input.
    private readonly KsTguiSearchBar _searchBar = new() { PlaceHolder = Loc.GetString("cargo-console-menu-search-bar-placeholder") };
    private readonly KsTguiTabs _categoryTabs = new() { Vertical = true, Candystripe = true };
    private readonly BoxContainer _productsBox = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 2 };

    /// <summary>
    ///     The name on each tab, the first being every category.
    /// </summary>
    private readonly List<string> _categoryNames = new();

    private List<ProtoId<CargoProductPrototype>> _catalogue = new();

    /// <summary>
    ///     The name of the shown category; null for all.
    /// </summary>
    private string? _category;

    /// <summary>
    ///     The player picked a product: it, and its price as shown.
    /// </summary>
    public event Action<CargoProductPrototype, string>? OnProductPressed;

    public KsTguiCargoCatalogPage(
        EntityUid console,
        IEntityManager entityManager,
        IPrototypeManager prototypeManager,
        SpriteSystem spriteSystem)
    {
        _console = console;
        _entityManager = entityManager;
        _prototypeManager = prototypeManager;
        _spriteSystem = spriteSystem;

        Orientation = LayoutOrientation.Horizontal;
        VerticalExpand = true;

        _searchBar.Input.OnTextChanged += _ => PopulateProducts();
        _categoryTabs.OnTabSelected += _ => OnCategorySelected();
        var categoryScroll = new KsTguiScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        categoryScroll.AddChild(_categoryTabs);

        var sidebarBox = new BoxContainer { Orientation = LayoutOrientation.Vertical, VerticalExpand = true, SeparationOverride = 6 };
        sidebarBox.AddChild(_searchBar);
        sidebarBox.AddChild(categoryScroll);

        var sidebar = new KsTguiSection { Fill = true, HorizontalExpand = true, SizeFlagsStretchRatio = 1f };
        sidebar.AddChild(sidebarBox);
        AddChild(sidebar);

        var productSection = new KsTguiSection { Fill = true, Scrollable = true, HorizontalExpand = true, SizeFlagsStretchRatio = 3f };
        productSection.AddChild(_productsBox);
        AddChild(productSection);
    }

    public void Populate(List<ProtoId<CargoProductPrototype>> catalogue)
    {
        _catalogue = catalogue;
        PopulateCategories();
        PopulateProducts();
    }

    /// <summary>
    ///     The products of the catalogue this console is allowed to order.
    /// </summary>
    private IEnumerable<CargoProductPrototype> AllowedProducts()
    {
        var allowedGroups = _entityManager.GetComponentOrNull<CargoOrderConsoleComponent>(_console)?.AllowedGroups;

        foreach (var productId in _catalogue)
        {
            var product = _prototypeManager.Index(productId);
            if (allowedGroups == null || allowedGroups.Contains(product.Group))
                yield return product;
        }
    }

    private void OnCategorySelected()
    {
        var index = _categoryTabs.SelectedIndex;
        if (index < 0 || index >= _categoryNames.Count)
            return;

        _category = index == 0 ? null : _categoryNames[index];
        _searchBar.Input.Text = "";
        PopulateProducts();
    }

    private void PopulateCategories()
    {
        _categoryNames.Clear();
        _categoryTabs.RemoveAllChildren();

        var counts = new Dictionary<string, int>();
        var total = 0;
        foreach (var product in AllowedProducts())
        {
            var category = Loc.GetString(product.Category);
            counts[category] = counts.GetValueOrDefault(category) + 1;
            total++;
        }

        _categoryNames.Add(Loc.GetString("cargo-console-menu-populate-categories-all-text"));
        _categoryNames.AddRange(counts.Keys.OrderBy(name => name));

        // The tabs are rebuilt under a selection that stays: the category is kept, and a vanished one falls back to all.
        var selected = _category == null ? 0 : _categoryNames.IndexOf(_category);
        if (selected < 0)
        {
            _category = null;
            selected = 0;
        }

        for (var i = 0; i < _categoryNames.Count; i++)
        {
            var count = i == 0 ? total : counts[_categoryNames[i]];
            _categoryTabs.AddTab(_categoryNames[i], count: count.ToString(), selected: i == selected);
        }
    }

    private void PopulateProducts()
    {
        _productsBox.RemoveAllChildren();
        var products = AllowedProducts().ToList();
        products.Sort((x, y) => string.Compare(x.Name, y.Name, StringComparison.CurrentCultureIgnoreCase));

        var search = _searchBar.Input.Text.Trim().ToLowerInvariant();
        foreach (var product in products)
        {
            if (!IsShown(product, search))
                continue;

            var cost = Loc.GetString("cargo-console-menu-points-amount", ("amount", product.Cost.ToString()));
            var row = new KsTguiCargoProductRow(product, _spriteSystem.Frame0(product.Icon), product.Name, cost)
            {
                ToolTip = product.Description,
            };
            row.OnPressed += _ => OnProductPressed?.Invoke(product, cost);
            _productsBox.AddChild(row);
        }
    }

    /// <summary>
    ///     A search looks through every category, as the stock console's does; without one, the picked category shows.
    /// </summary>
    private bool IsShown(CargoProductPrototype product, string search)
    {
        if (search.Length != 0)
        {
            return product.Name.ToLowerInvariant().Contains(search) ||
                   product.Description.ToLowerInvariant().Contains(search);
        }

        return _category == null || Loc.GetString(product.Category).Equals(_category);
    }
}
