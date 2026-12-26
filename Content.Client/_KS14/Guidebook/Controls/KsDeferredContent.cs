using Content.Client.UserInterface.ControlExtensions;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Guidebook.Controls;

/// <summary>
///     The contents of a collapsed section, built the first time it opens. A page with hundreds of sections pays for the
///         controls of the ones a reader looks at, while a search still finds text in all of them.
/// </summary>
public sealed class KsDeferredContent
{
    private readonly Control _container;
    private readonly List<Func<Control>> _builders = new();

    private bool _built;
    private List<string>? _searchText;

    /// <summary>
    ///     Raised with the container once its contents are in it.
    /// </summary>
    public event Action<Control>? OnBuilt;

    /// <param name="body">What the section shows and hides.</param>
    /// <param name="container">Where in the body the contents go.</param>
    public KsDeferredContent(CollapsibleBody body, Control container)
    {
        _container = container;
        body.OnVisibilityChanged += _ =>
        {
            // Also raised when only a parent was shown, so ask the body itself.
            if (body.Visible)
                Build();
        };
    }

    public void Add(Func<Control> builder)
    {
        _builders.Add(builder);
    }

    public bool ContainsText(string query)
    {
        // Once built, the contents are searched like any other control.
        if (_built)
            return false;

        _searchText ??= CollectSearchText();
        foreach (var text in _searchText)
        {
            if (text.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private void Build()
    {
        if (_built)
            return;

        _built = true;
        _searchText = null;
        foreach (var builder in _builders)
        {
            _container.AddChild(builder());
        }

        OnBuilt?.Invoke(_container);
    }

    /// <summary>
    ///     Reads the text off the real contents, so it can't disagree with what the section shows once open.
    /// </summary>
    private List<string> CollectSearchText()
    {
        var searchText = new List<string>();
        foreach (var builder in _builders)
        {
            var control = builder();
            control.KsCollectText(searchText);
            // Every new control waits for a style update, in the tree or not. Only a disposed one is skipped.
            control.Dispose();
        }

        return searchText;
    }
}
