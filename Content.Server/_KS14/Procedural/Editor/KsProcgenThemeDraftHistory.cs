using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Bounded volatile authoring history. Saving remains an independent immutable library revision.</summary>
internal sealed class KsProcgenThemeDraftHistory
{
    internal const int MaximumEntries = 64;
    private readonly List<KsProcgenThemeEditorValues> _past = new();
    private readonly List<KsProcgenThemeEditorValues> _future = new();
    internal bool CanUndo => _past.Count != 0;
    internal bool CanRedo => _future.Count != 0;

    internal KsProcgenThemeEditorValues? Peek(bool redo) =>
        (redo ? _future : _past) is { Count: > 0 } entries ? entries[^1].Copy() : null;

    internal void Record(KsProcgenThemeEditorValues current, KsProcgenThemeEditorValues next)
    {
        if (current.SameValues(next)) return;
        Push(_past, current);
        _future.Clear();
    }

    internal void Restore(bool redo, KsProcgenThemeEditorValues current)
    {
        var source = redo ? _future : _past;
        if (source.Count == 0) throw new InvalidOperationException("History must be validated before restoration.");
        Push(redo ? _past : _future, current);
        source.RemoveAt(source.Count - 1);
    }

    private static void Push(List<KsProcgenThemeEditorValues> entries, KsProcgenThemeEditorValues values)
    {
        if (entries.Count == MaximumEntries) entries.RemoveAt(0);
        entries.Add(values.Copy());
    }
}
