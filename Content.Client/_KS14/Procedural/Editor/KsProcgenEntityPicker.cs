using System.Linq;
using Content.Shared.Localizations;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Procedural.Editor;

/// <summary>Local prototype selection using native spawn-menu icons; never starts map placement.</summary>
public sealed partial class KsProcgenEntityPicker : BoxContainer
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private ContentLocalizationManager _localization = default!;

    private const int PageSize = 12;
    private sealed record Entry(EntityPrototype Prototype, string Name, string Description);
    private readonly LineEdit _input = new();
    private readonly Button _browse = new();
    private readonly Label _selection = new() { ClipText = true };
    private readonly BoxContainer _browser = new() { Orientation = LayoutOrientation.Vertical };
    private readonly LineEdit _search = new();
    private readonly BoxContainer _results = new() { Orientation = LayoutOrientation.Vertical };
    private readonly Button _previous = new();
    private readonly Button _next = new();
    private readonly Label _count = new();
    private Entry[]? _catalog;
    private Entry[] _matches = [];
    private int _page;

    public event Action? Changed;
    public event Action? BrowserOpened;
    public event Action? BrowserClosed;
    public string Text
    {
        get => _input.Text;
        set { _input.Text = value; RefreshSelection(); }
    }

    public KsProcgenEntityPicker()
    {
        IoCManager.InjectDependencies(this);
        Orientation = LayoutOrientation.Vertical;
        var header = new BoxContainer();
        _input.HorizontalExpand = true;
        header.AddChild(_input);
        header.AddChild(_browse);
        AddChild(header);
        AddChild(_selection);
        AddChild(_browser);
        _browse.Text = Loc.GetString("ks-procgen-theme-picker-browse");
        _search.PlaceHolder = Loc.GetString("ks-procgen-theme-picker-search");
        _previous.Text = Loc.GetString("ks-procgen-theme-picker-previous");
        _next.Text = Loc.GetString("ks-procgen-theme-picker-next");
        _browser.Visible = false;
        _browser.AddChild(_search);
        _browser.AddChild(_count);
        _browser.AddChild(_results);
        var navigation = new BoxContainer();
        navigation.AddChild(_previous);
        navigation.AddChild(_next);
        _browser.AddChild(navigation);
        _input.OnTextChanged += _ => { RefreshSelection(); Changed?.Invoke(); };
        _search.OnTextChanged += _ => Filter();
        _previous.OnPressed += _ => { _page--; RenderPage(); };
        _next.OnPressed += _ => { _page++; RenderPage(); };
        RefreshSelection();
        _browse.OnPressed += _ =>
        {
            if (_browser.Visible) { Collapse(); return; }
            BrowserOpened?.Invoke();
            _catalog = _prototypes.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract && !prototype.HideSpawnMenu)
                .Select(prototype => new Entry(prototype, _localization.GetLocalizedPrototypeName(prototype),
                    _localization.GetLocalizedPrototypeDescription(prototype)))
                .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.Prototype.ID, StringComparer.Ordinal).ToArray();
            _browser.Visible = true;
            Filter();
        };
    }

    private void RefreshSelection()
    {
        if (!_prototypes.TryIndex<EntityPrototype>(_input.Text, out var prototype) || prototype.Abstract)
        {
            _selection.Text = Loc.GetString("ks-procgen-theme-picker-unknown");
            _selection.ToolTip = _selection.Text;
            return;
        }
        var name = _localization.GetLocalizedPrototypeName(prototype);
        _selection.Text = Loc.GetString("ks-procgen-theme-picker-selected", ("name", name));
        _selection.ToolTip = _localization.GetLocalizedPrototypeDescription(prototype);
    }

    private void Filter()
    {
        if (_catalog == null) return;
        var query = _search.Text.Trim();
        _matches = _catalog.Where(entry => entry.Prototype.ID.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        _page = 0;
        RenderPage();
    }

    private void RenderPage()
    {
        _results.RemoveAllChildren();
        var pages = Math.Max(1, (_matches.Length + PageSize - 1) / PageSize);
        _page = Math.Clamp(_page, 0, pages - 1);
        _count.Text = Loc.GetString("ks-procgen-theme-picker-count", ("count", _matches.Length),
            ("page", _page + 1), ("pages", pages));
        _previous.Disabled = _page == 0;
        _next.Disabled = _page == pages - 1;
        foreach (var entry in _matches.Skip(_page * PageSize).Take(PageSize))
        {
            var button = new EntitySpawnButton { Prototype = entry.Prototype };
            button.EntityLabel.Text = string.IsNullOrEmpty(entry.Prototype.EditorSuffix)
                ? entry.Name : $"{entry.Name} [{entry.Prototype.EditorSuffix}]";
            button.ActualButton.ToolTip = $"{entry.Prototype.ID}\n{entry.Description}";
            button.EntityTextureRects.SetPrototype(entry.Prototype.ID);
            button.ActualButton.OnPressed += _ =>
            {
                Text = entry.Prototype.ID;
                Changed?.Invoke();
                Collapse();
            };
            _results.AddChild(button);
        }
    }

    public void CloseBrowser() => Collapse();

    protected override void ExitedTree()
    {
        base.ExitedTree();
        Collapse();
    }

    private void Collapse()
    {
        _browser.Visible = false;
        _results.RemoveAllChildren();
        _catalog = null;
        _matches = [];
        BrowserClosed?.Invoke();
    }
}
