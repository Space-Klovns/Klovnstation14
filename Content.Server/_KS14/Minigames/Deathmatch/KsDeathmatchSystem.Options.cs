using System.Linq;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Ghost;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames.Deathmatch;

// What the lobby window offers (arena and loadout), the player limits, and whether the match can start.
public sealed partial class KsDeathmatchSystem
{
    public const string MapOption = "map";
    public const string LoadoutOption = "loadout";

    private static readonly LocId MapOptionLabel = "ks-deathmatch-option-map";
    private static readonly LocId LoadoutOptionLabel = "ks-deathmatch-option-loadout";

    [SubscribeLocalEvent]
    private void OnGetOptions(Entity<KsDeathmatchComponent> entity, ref KsGetMinigameOptionsEvent args)
    {
        var maps = GetMaps(args.Settings);

        var mapChoices = ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>()
            .OrderBy(map => map.ID)
            .Select(map => new KsMinigameChoice(map.ID, map.Name, map.Description))
            .ToList();
        args.Options.Add(new KsMinigameOption(MapOption, MapOptionLabel, KsMinigameOptionScope.Host, mapChoices,
            AllowRandom: true, ShowInBrowser: true));

        var loadoutChoices = maps
            .SelectMany(map => map.Loadouts)
            .Distinct()
            .OrderBy(id => id.Id)
            .Select(id => ProtoMan.Index(id))
            .Select(loadout => new KsMinigameChoice(loadout.ID, loadout.Name, loadout.Description))
            .ToList();
        args.Options.Add(new KsMinigameOption(LoadoutOption, LoadoutOptionLabel, KsMinigameOptionScope.Player, loadoutChoices));
    }

    [SubscribeLocalEvent]
    private void OnGetLimits(Entity<KsDeathmatchComponent> entity, ref KsGetMinigamePlayerLimitsEvent args)
    {
        var maps = GetMaps(args.Settings);
        if (maps.Count == 0)
            return;

        args.Min = Math.Max(args.Min, maps.Min(map => map.MinPlayers));
        args.Max = Math.Min(args.Max, maps.Max(map => map.MaxPlayers));
    }

    [SubscribeLocalEvent]
    private void OnCanStart(Entity<KsDeathmatchComponent> entity, ref KsMinigameCanStartEvent args)
    {
        if (!ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>().Any())
        {
            args.Cancelled = true;
            args.Reason = KsPopupMessage.Create("ks-deathmatch-refused-no-maps");
            return;
        }

        foreach (var session in _lobbies.GetMemberSessions((entity, Comp<KsMinigameLobbyComponent>(entity))))
        {
            if (IsGhost(session))
                continue;

            args.Cancelled = true;
            args.Reason = KsPopupMessage.Create("ks-deathmatch-refused-not-ghost", ("name", session.Name));
            return;
        }
    }

    /// <summary>The chosen arena, or every arena while it is random.</summary>
    private List<KsDeathmatchMapPrototype> GetMaps(IReadOnlyDictionary<string, string> settings)
    {
        if (settings.TryGetValue(MapOption, out var chosen) && ProtoMan.TryIndex<KsDeathmatchMapPrototype>(chosen, out var map))
            return [map];

        return ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>().ToList();
    }

    /// <summary>Whether the session is a ghost that is also its mind's current entity: the one a match can lend a body to.</summary>
    private bool IsGhost(ICommonSession session)
    {
        return session.AttachedEntity is { } entity
               && HasComp<GhostComponent>(entity)
               && _mindSystem.TryGetMind(session, out _, out var mind)
               && mind.CurrentEntity == entity;
    }
}
