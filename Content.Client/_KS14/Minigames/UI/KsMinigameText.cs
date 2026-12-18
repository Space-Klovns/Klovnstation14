using Content.Shared._KS14.Minigames;

namespace Content.Client._KS14.Minigames.UI;

/// <summary>Small shared helpers for turning minigame numbers into window text.</summary>
public static class KsMinigameText
{
    /// <summary>A player count, or the "∞" a lobby with no cap shows. The number on the wire stays <see cref="int.MaxValue"/>.</summary>
    public static string MaxText(int max)
        => max == KsMinigamePrototype.UnlimitedPlayers ? Loc.GetString("ks-tgui-minigames-unlimited") : max.ToString();
}
