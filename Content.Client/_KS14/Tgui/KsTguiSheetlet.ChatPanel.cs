using Content.Client._KS14.Tgui.Chat;
using Content.Client.Stylesheets.Fonts;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Content.Client.Stylesheets.StylesheetHelpers;

namespace Content.Client._KS14.Tgui;

public sealed partial class KsTguiSheetlet
{
    /// <summary>
    ///     Rules for the tgui chat panel and say bar.
    /// </summary>
    private void AddChatPanelRules(List<StyleRule> rules)
    {
        // A TextEdit has no font rule of its own, and would be drawn in the engine's default. tgui-say's textarea is 1.1rem.
        var sayFont = IoCManager.Resolve<KsTguiFonts>().GetFont(13);
        rules.Add(E<TextEdit>().Class(KsTguiSayBar.StyleClassEdit).Prop("font", sayFont));

        // An output panel measures each line's height by its own font, not by the fonts in the line, so it has to be the
        //      message size the player set: one rule per size, and the box swaps the class.
        var fonts = IoCManager.Resolve<KsTguiFonts>();
        for (var size = KsTguiChatSettings.MinFontSize; size <= KsTguiChatSettings.MaxFontSize; size++)
        {
            rules.Add(E<OutputPanel>().Class(KsTguiChatHeader.StyleClassOutputSize(size)).Prop("font", fonts.GetFont(size)));
        }

        // 12 for the settings' inputs.
        rules.Add(E<LineEdit>().Class(KsTguiChatSettings.StyleClassInput).Prop("font", fonts.GetFont(12)));
        rules.Add(E<TextEdit>().Class(KsTguiChatSettings.StyleClassInput).Prop("font", fonts.GetFont(12)));
    }
}
