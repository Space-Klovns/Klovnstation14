using System.Linq;
using Content.Server.Popups;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Console;

namespace Content.Server._KS14.Administration.Outfit;

/// <summary>
///     Tells whoever set an outfit which of its items nothing on the target could hold.
/// </summary>
public sealed partial class KsOutfitReportSystem : EntitySystem
{
    [Dependency] private PopupSystem _popupSystem = default!;

    /// <summary>
    ///     A popup for a player, so that it follows their language, and a line of output on the server's console.
    /// </summary>
    public void ReportUnplaced(IConsoleShell shell, IReadOnlyCollection<EntityUid> unplaced)
    {
        if (CreateMessage(unplaced) is not { } message)
            return;

        if (shell.Player is { } player)
            _popupSystem.PopupCursor(message, player, PopupType.MediumCaution);
        else
            shell.WriteLine(message.Format(EntityManager));
    }

    /// <summary>
    ///     Names each kind of item once, with its count. By prototype, since the admin may be too far away to know the entities.
    /// </summary>
    public KsPopupMessage? CreateMessage(IReadOnlyCollection<EntityUid> unplaced)
    {
        if (unplaced.Count == 0)
            return null;

        var items = unplaced
            .Select(itemUid => Prototype(itemUid)?.ID)
            .OfType<string>()
            .GroupBy(prototypeId => prototypeId)
            .Select(group => KsPopupMessage.Create("ks-outfit-unplaced-item",
                ("item", new KsPopupPrototypeName(group.Key)),
                ("count", group.Count())))
            .ToArray();

        return KsPopupMessage.Create("ks-outfit-unplaced", ("items", new KsPopupMessageList(", ", items)));
    }
}
