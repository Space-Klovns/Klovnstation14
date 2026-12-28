using System.Numerics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Verbs.UI;

public sealed partial class VerbMenuElement
{
    /// <summary>
    ///     What a disabled verb's text and icon are faded to, as its background is too close to an enabled one's to tell.
    /// </summary>
    public static readonly Color KsDisabledModulate = Color.White.WithAlpha(0.45f);

    private void KsShowDisabled()
    {
        if (!Disabled)
            return;

        Label.Modulate = KsDisabledModulate;
        Icon.Modulate = KsDisabledModulate;
    }

    /// <summary>
    ///     Shows an entity in place of the icon.
    /// </summary>
    public void KsSetIconEntity(EntityUid uid)
    {
        var spriteView = new SpriteView
        {
            OverrideDirection = Direction.South,
            SetSize = new Vector2(ElementHeight, ElementHeight),
        };
        spriteView.SetEntity(uid);

        Icon.RemoveAllChildren();
        Icon.AddChild(spriteView);
    }
}
