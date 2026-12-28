using Content.Client._KS14.Tgui.Chat;
using Content.Shared._KS14.CCVar;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Chat.Widgets;

// The tgui chat panel's message size. It is applied twice, and both are needed: to the sizes written in each line, and to the
// output panel's own font, which is what it measures a line's height with.
public partial class ChatBox
{
    private string? _ksFontSizeClass;

    /// <summary>
    ///     The configured size, kept to the sizes there is a style rule for: the console can set anything.
    /// </summary>
    private int KsFontSize => Math.Clamp(_ksConfig.GetCVar(KsCCVars.TguiChatFontSize),
        KsTguiChatSettings.MinFontSize,
        KsTguiChatSettings.MaxFontSize);

    private void KsWatchFontSize()
    {
        _ksConfig.OnValueChanged(KsCCVars.TguiChatFontSize, KsOnFontSizeChanged);

        // It may have changed while this box was out of the tree.
        if (KsTguiActive && _ksFontSizeClass != KsTguiChatHeader.StyleClassOutputSize(KsFontSize))
            KsOnFontSizeChanged(KsFontSize);
    }

    private void KsUnwatchFontSize()
    {
        _ksConfig.UnsubValueChanged(KsCCVars.TguiChatFontSize, KsOnFontSizeChanged);
    }

    private void KsOnFontSizeChanged(int size)
    {
        if (!KsTguiActive)
            return;

        KsApplyFontSizeClass();
        Repopulate();
    }

    private void KsApplyFontSizeClass()
    {
        if (_ksFontSizeClass != null)
            Contents.RemoveStyleClass(_ksFontSizeClass);

        _ksFontSizeClass = KsTguiActive ? KsTguiChatHeader.StyleClassOutputSize(KsFontSize) : null;

        if (_ksFontSizeClass != null)
            Contents.AddStyleClass(_ksFontSizeClass);
    }

    /// <summary>
    ///     One line of the output. On tgui it is at the configured size, the sizes the server wrote scaled along with it.
    ///         A line whose markup is broken shows it as plain text: throwing would take every line after it along.
    /// </summary>
    private FormattedMessage KsBuildLine(string markup, Color color)
    {
        var line = FormattedMessage.FromMarkupPermissive(markup);
        var formatted = new FormattedMessage(line.Count + 4);
        formatted.PushColor(color);

        if (KsTguiActive)
        {
            var size = KsFontSize;
            KsScaleFontSizes(line, size);
            formatted.PushTag(new MarkupNode("font", null, new() { ["size"] = new MarkupParameter(size) }));
            formatted.AddMessage(line);
            formatted.Pop();
        }
        else
        {
            formatted.AddMessage(line);
        }

        formatted.Pop();
        return formatted;
    }

    /// <summary>
    ///     A written size is relative to the engine's default, so a whisper stays smaller than speech at any setting.
    ///         Changes the nodes in place: they have to be freshly parsed ones.
    /// </summary>
    private static void KsScaleFontSizes(FormattedMessage line, int size)
    {
        foreach (var node in line.Nodes)
        {
            if (node.Name != "font" ||
                !node.Attributes.TryGetValue("size", out var parameter) ||
                parameter.LongValue is not { } written)
            {
                continue;
            }

            var scaled = (long)Math.Round(written * size / (double)FontTag.DefaultSize);
            node.Attributes["size"] = new MarkupParameter(Math.Max(1L, scaled));
        }
    }
}
