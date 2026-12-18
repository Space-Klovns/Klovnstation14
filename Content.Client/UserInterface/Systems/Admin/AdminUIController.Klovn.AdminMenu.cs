using Content.Client._KS14.Administration.AdminMenu;

namespace Content.Client.UserInterface.Systems.Admin;

public sealed partial class AdminUIController
{
    /// <summary>
    ///     The F7 menu window, made on entering the game. It is in no UI root until it is first opened, so it can't be found
    ///         by searching the tree.
    /// </summary>
    public KsAdminMenuWindow? KsMenuWindow => _window;
}
