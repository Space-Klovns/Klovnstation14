using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Bounded volatile authoring history. Saving remains an independent immutable library revision.</summary>
internal sealed class KsProcgenThemeDraftHistory
{
    internal const int MaximumEntries = 64;
    private sealed record Entry(KsProcgenThemeEditorValues Values, KsProcgenUtilityDraft? Utilities, KsProcgenElectricalBaseOrigin Origin);
    private readonly List<Entry> _past = new();
    private readonly List<Entry> _future = new();
    internal bool CanUndo => _past.Count != 0;
    internal bool CanRedo => _future.Count != 0;

    internal KsProcgenThemeEditorValues? Peek(bool redo) =>
        (redo ? _future : _past) is { Count: > 0 } entries ? entries[^1].Values.Copy() : null;

    internal KsProcgenUtilityDraft? PeekUtilities(bool redo) =>
        (redo ? _future : _past) is { Count: > 0 } entries ? entries[^1].Utilities : null;

    internal KsProcgenElectricalBaseOrigin PeekOrigin(bool redo) =>
        (redo ? _future : _past) is { Count: > 0 } entries ? entries[^1].Origin : KsProcgenElectricalBaseOrigin.CapturedNative;

    internal void Record(KsProcgenThemeEditorValues current, KsProcgenThemeEditorValues next,
        KsProcgenUtilityDraft? utilities = null, bool force = false, KsProcgenElectricalBaseOrigin origin = KsProcgenElectricalBaseOrigin.CapturedNative)
    {
        if (!force && current.SameValues(next)) return;
        Push(_past, current, utilities, origin);
        _future.Clear();
    }

    internal void Restore(bool redo, KsProcgenThemeEditorValues current, KsProcgenUtilityDraft? utilities = null, KsProcgenElectricalBaseOrigin origin = KsProcgenElectricalBaseOrigin.CapturedNative)
    {
        var source = redo ? _future : _past;
        if (source.Count == 0) throw new InvalidOperationException("History must be validated before restoration.");
        Push(redo ? _past : _future, current, utilities, origin);
        source.RemoveAt(source.Count - 1);
    }

    private static void Push(List<Entry> entries, KsProcgenThemeEditorValues values, KsProcgenUtilityDraft? utilities, KsProcgenElectricalBaseOrigin origin)
    {
        if (entries.Count == MaximumEntries) entries.RemoveAt(0);
        entries.Add(new(values.Copy(), utilities, origin));
    }
}
