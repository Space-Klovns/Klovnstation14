namespace Content.Shared.Verbs;

public sealed partial class VerbCategory
{
    /// <summary>
    ///     The body parts that can be hacked off with a held weapon, which is shown as its icon.
    /// </summary>
    public static readonly VerbCategory KsDismember =
        new("ks-dismember-verb-category", "/Textures/Interface/VerbIcons/die.svg.192dpi.png");
}
