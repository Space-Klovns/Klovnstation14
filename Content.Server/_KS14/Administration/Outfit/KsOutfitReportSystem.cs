using System.Linq;
using Content.Server.Popups;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.Station;
using Content.Shared.Popups;
using Robust.Shared.Console;

namespace Content.Server._KS14.Administration.Outfit;

/// <summary>
///     Tells whoever set an outfit which of its items the target could not take.
/// </summary>
public sealed partial class KsOutfitReportSystem : EntitySystem
{
    [Dependency] private PopupSystem _popupSystem = default!;

    /// <summary>
    ///     A popup for a player, so that it follows their language, and a line of output on the server's console.
    /// </summary>
    public void Report(IConsoleShell shell, KsGearPlacement placement)
    {
        if (CreateMessage(placement) is not { } message)
            return;

        if (shell.Player is { } player)
            _popupSystem.PopupCursor(message, player, PopupType.MediumCaution);
        else
            shell.WriteLine(message.Format(EntityManager));
    }

    private KsPopupMessage? CreateMessage(KsGearPlacement placement)
    {
        var parts = new List<KsPopupMessage>();

        // By prototype, since the admin may be too far away to know the entities.
        if (placement.Unplaced.Count > 0)
            parts.Add(CreatePart("ks-outfit-unplaced", GetPrototypeIds(placement.Unplaced)));

        if (placement.Unattached.Count > 0)
            parts.Add(CreatePart("ks-outfit-unattached", GetPrototypeIds(placement.Unattached)));

        if (placement.Missing.Count > 0)
            parts.Add(CreatePart("ks-outfit-missing", placement.Missing.Select(prototypeId => prototypeId.Id)));

        return parts.Count switch
        {
            0 => null,
            1 => parts[0],
            _ => KsPopupMessage.Create("ks-outfit-report", ("parts", new KsPopupMessageList(" ", parts.ToArray()))),
        };
    }

    private IEnumerable<string> GetPrototypeIds(List<EntityUid> itemUids)
    {
        return itemUids.Select(itemUid => Prototype(itemUid)?.ID).OfType<string>();
    }

    /// <summary>
    ///     Names each kind of item once, with its count.
    /// </summary>
    private static KsPopupMessage CreatePart(LocId messageId, IEnumerable<string> prototypeIds)
    {
        var items = prototypeIds
            .GroupBy(prototypeId => prototypeId)
            .Select(group => KsPopupMessage.Create("ks-outfit-item",
                ("item", new KsPopupPrototypeName(group.Key)),
                ("count", group.Count())))
            .ToArray();

        return KsPopupMessage.Create(messageId, ("items", new KsPopupMessageList(", ", items)));
    }
}
