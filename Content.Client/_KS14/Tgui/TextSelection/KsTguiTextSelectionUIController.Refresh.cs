using Robust.Client.UserInterface.Controls;

namespace Content.Client._KS14.Tgui.TextSelection;

// Keeping the selection on the same text when the control it is in changes.
public sealed partial class KsTguiTextSelectionUIController
{
    /// <summary>
    ///     Makes the document if there is none, or if the control's text or size has changed since.
    /// </summary>
    private bool Refresh()
    {
        if (_target == null)
            return false;

        if (_document != null && ComputeKey(_target) == _key)
            return true;

        // A message list moves under a selection as lines arrive and the oldest go; keep the selection on the same lines.
        var oldDocument = _document;
        var oldTexts = _entryTexts;
        var oldAnchor = _anchor;
        var oldCaret = _caret;

        if (!Rebuild())
            return false;

        if (oldDocument == null || (oldAnchor == oldCaret))
            return true;

        if (_target is OutputPanel && oldTexts != null && _entryTexts != null)
        {
            var shift = FindShift(oldTexts, _entryTexts);
            if (shift < 0)
                return false;

            _anchor = Remap(oldDocument, _document!, oldAnchor, shift);
            _caret = Remap(oldDocument, _document!, oldCaret, shift);
            return _anchor >= 0 && _caret >= 0;
        }

        // Anything else that changed is different text.
        return false;
    }

    private static int FindShift(string[] oldTexts, string[] newTexts)
    {
        if (oldTexts.Length == 0)
            return -1;

        for (var shift = 0; shift + oldTexts.Length <= newTexts.Length; shift++)
        {
            if (newTexts[shift] == oldTexts[0] && newTexts[shift + oldTexts.Length - 1] == oldTexts[^1])
                return shift;
        }

        return -1;
    }

    private static int Remap(KsTextDocument oldDocument, KsTextDocument newDocument, int caret, int shift)
    {
        for (var i = 0; i < oldDocument.Parts.Count; i++)
        {
            var part = oldDocument.Parts[i];
            if (caret > part.FirstGlyph + part.Layout.Glyphs.Count)
                continue;

            var newPart = newDocument.Parts[i + shift];
            return newPart.FirstGlyph + (caret - part.FirstGlyph);
        }

        return -1;
    }

    /// <summary>
    ///     A message of a panel was replaced in place, which nothing about the panel shows. The selection stays on its text if
    ///         that was another message, and is let go if it was one it covers.
    /// </summary>
    public void OnMessageReplaced(OutputPanel panel, int index)
    {
        if (panel != _target || _document == null)
            return;

        // Messages came or went in the same frame, so the index is not into this document.
        if (ComputeKey(panel) != _key)
        {
            ClearSelection();
            return;
        }

        var part = _document.Parts[index];
        var partEnd = part.FirstGlyph + part.Layout.Glyphs.Count;
        var first = Math.Min(_anchor, _caret);
        var last = Math.Max(_anchor, _caret);
        var oldGlyphCount = _document.GlyphCount;

        if (first < partEnd && last > part.FirstGlyph || !Rebuild())
        {
            ClearSelection();
            return;
        }

        if (first < partEnd)
            return;

        var shift = _document.GlyphCount - oldGlyphCount;
        _anchor += shift;
        _caret += shift;
    }
}
