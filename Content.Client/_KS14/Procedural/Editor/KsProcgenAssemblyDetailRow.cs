using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.Client._KS14.Procedural.Editor;

/// <summary>One active detail body per editor host, independent of the server draft.</summary>
public sealed class KsProcgenAssemblyDetailSelection
{
    private Action? _close;
    private Action? _refresh;

    internal void Select(Action close, Action refresh)
    {
        var previous = _close;
        _close = _refresh = null;
        previous?.Invoke();
        _close = close; _refresh = refresh;
    }

    internal void Release(Action close)
    {
        if (_close != close) return;
        _close = _refresh = null;
    }

    internal void Refresh() => _refresh?.Invoke();
}

internal sealed record KsProcgenAssemblyDetailSession<T>(BoxContainer Root, Func<T> Read,
    Func<Dictionary<string, string>> ReadNumericText);

/// <summary>Data-backed summary row; collapsing captures values and releases all detail controls.</summary>
internal sealed class KsProcgenAssemblyDetailRow<T> : BoxContainer
{
    private T _stored;
    private readonly Func<T, T> _copy;
    private readonly Func<T, string> _id;
    private readonly Func<T, IReadOnlyDictionary<string, string>, KsProcgenAssemblyDetailSession<T>> _create;
    private readonly KsProcgenAssemblyDetailSelection _selection;
    private readonly string _kind;
    private readonly CollapsibleHeading _heading = new();
    private readonly CollapsibleBody _body = new();
    private readonly Collapsible _fold;
    private Dictionary<string, string> _numericText = new(StringComparer.Ordinal);
    private KsProcgenAssemblyDetailSession<T>? _session;

    internal KsProcgenAssemblyDetailRow(T values, Func<T, T> copy, Func<T, string> id, string kind,
        KsProcgenAssemblyDetailSelection selection,
        Func<T, IReadOnlyDictionary<string, string>, KsProcgenAssemblyDetailSession<T>> create)
    {
        _stored = copy(values); _copy = copy; _id = id; _kind = kind; _selection = selection; _create = create;
        Orientation = LayoutOrientation.Vertical;
        _fold = new(_heading, _body);
        AddChild(_fold);
        RefreshTitle();
        _heading.OnToggled += args => { if (args.Pressed) Expand(); else Collapse(); };
    }

    internal T Read() => _session is { } session ? session.Read() : _copy(_stored);

    internal void Expand()
    {
        if (_session != null) return;
        _selection.Select(Collapse, RefreshTitle);
        _session = _create(_copy(_stored), _numericText);
        _body.AddChild(_session.Root);
        _fold.BodyVisible = true;
        RefreshTitle();
    }

    private void Collapse()
    {
        if (_session is { } session)
        {
            _stored = session.Read();
            // Invalid numeric text must survive selection changes just like valid text.
            _numericText = session.ReadNumericText();
            _session = null;
            _body.RemoveAllChildren();
        }
        _fold.BodyVisible = false;
        _selection.Release(Collapse);
        RefreshTitle();
    }

    private void RefreshTitle() => _heading.Title = Loc.GetString("ks-procgen-theme-assembly-fold-" + _kind, ("id", _id(Read())));

    protected override void ExitedTree()
    {
        base.ExitedTree();
        Collapse();
    }
}
