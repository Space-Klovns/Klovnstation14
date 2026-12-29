namespace Content.Shared.Verbs;

public partial class Verb
{
    /// <summary>
    ///     Left out of the right-click menu, so it only runs from its shortcut, as an alt-click verb whose entry the
    ///         menu shows elsewhere.
    /// </summary>
    public bool KsHiddenInMenu;

    /// <summary>
    ///     An entity to show as the icon of this verb's <see cref="Category"/>, in place of the category's own.
    /// </summary>
    public NetEntity? KsCategoryIconEntity;
}
