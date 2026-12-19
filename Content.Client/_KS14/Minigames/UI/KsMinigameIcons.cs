using Content.Client._KS14.Tgui.Controls;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>Turns the glyph name a minigame prototype gives into a tgui icon.</summary>
public static class KsMinigameIcons
{
    private static readonly Dictionary<string, string> Glyphs = new()
    {
        ["skull"] = KsTguiIcons.Skull,
        ["ghost"] = KsTguiIcons.Ghost,
        ["users"] = KsTguiIcons.Users,
        ["star"] = KsTguiIcons.Star,
        ["gavel"] = KsTguiIcons.Gavel,
        ["bolt"] = KsTguiIcons.Bolt,
        ["fire"] = KsTguiIcons.Fire,
        ["heart"] = KsTguiIcons.Heart,
        ["flask"] = KsTguiIcons.Flask,
    };

    /// <summary>The glyph for a prototype's icon name; a plus for none or an unknown one.</summary>
    public static string Resolve(string? name)
    {
        return name != null && Glyphs.TryGetValue(name, out var glyph) ? glyph : KsTguiIcons.Plus;
    }
}
