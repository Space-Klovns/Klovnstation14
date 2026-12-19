using Robust.Client.UserInterface.Controls;

namespace Content.Client.UserInterface.Systems.Ghost.Widgets;

public sealed partial class GhostGui
{
    /// <summary>The button that opens the minigames window.</summary>
    public BaseButton MinigamesButton => KsMinigamesButton;

    /// <summary>The minigames button shows only while the server has minigames switched on.</summary>
    public void SetMinigamesEnabled(bool enabled)
        => KsMinigamesButton.Visible = enabled;
}
