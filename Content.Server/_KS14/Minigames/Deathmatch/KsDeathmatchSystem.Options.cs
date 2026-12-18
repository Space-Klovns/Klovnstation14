using System.Linq;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Ghost;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames.Deathmatch;

// What the lobby window offers (arena, loadout and protected arena), the player limits, and whether the match can start.
public sealed partial class KsDeathmatchSystem
{
    public const string MapOption = "map";
    public const string LoadoutOption = "loadout";
    public const string ProtectedArenaOption = "protected-arena";
    public const string ProtectedArenaOn = "on";
    public const string ProtectedArenaOff = "off";

    private static readonly LocId MapOptionLabel = "ks-deathmatch-option-map";
    private static readonly LocId LoadoutOptionLabel = "ks-deathmatch-option-loadout";
    private static readonly LocId ProtectedArenaLabel = "ks-deathmatch-option-protected-arena";
    private static readonly LocId ProtectedArenaOnName = "ks-deathmatch-protected-arena-on";
    private static readonly LocId ProtectedArenaOffName = "ks-deathmatch-protected-arena-off";
    private static readonly LocId RefusedNoMaps = "ks-deathmatch-refused-no-maps";
    private static readonly LocId RefusedNotGhost = "ks-deathmatch-refused-not-ghost";
    private static readonly ProtoId<KsMinigameModifierPrototype> AnyLoadoutModifier = "KsModifierAnyLoadout";

    [SubscribeLocalEvent]
    private void OnGetOptions(Entity<KsDeathmatchComponent> entity, ref KsGetMinigameOptionsEvent args)
    {
        var maps = GetMaps(args.Settings);
        var lobby = (entity.Owner, Comp<KsMinigameLobbyComponent>(entity));
        var anyLoadout = _modifiers.IsSelected(lobby, AnyLoadoutModifier);

        var mapChoices = ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>()
            .OrderBy(map => map.ID)
            .Select(map => new KsMinigameChoice(map.ID, map.Name, map.Description))
            .ToList();
        args.Options.Add(new KsMinigameOption(MapOption, MapOptionLabel, KsMinigameOptionScope.Host, mapChoices,
            AllowRandom: true, ShowInBrowser: true));

        // Any Loadout offers every loadout, not only the chosen map's.
        var loadoutChoices = (anyLoadout
                ? ProtoMan.EnumeratePrototypes<KsDeathmatchLoadoutPrototype>().Select(loadout => (ProtoId<KsDeathmatchLoadoutPrototype>) loadout.ID)
                : maps.SelectMany(map => map.Loadouts).Distinct())
            .Select(id => ProtoMan.Index(id))
            .OrderBy(loadout => loadout.ID)
            .Select(loadout => new KsMinigameChoice(loadout.ID, loadout.Name, loadout.Description, PreviewGear: loadout.Gear))
            .ToList();
        args.Options.Add(new KsMinigameOption(LoadoutOption, LoadoutOptionLabel, KsMinigameOptionScope.Player, loadoutChoices));

        args.Options.Add(new KsMinigameOption(ProtectedArenaOption, ProtectedArenaLabel, KsMinigameOptionScope.Host,
            new List<KsMinigameChoice>
            {
                new(ProtectedArenaOn, ProtectedArenaOnName),
                new(ProtectedArenaOff, ProtectedArenaOffName),
            },
            AllowRandom: false));
    }

    [SubscribeLocalEvent]
    private void OnGetLimits(Entity<KsDeathmatchComponent> entity, ref KsGetMinigamePlayerLimitsEvent args)
    {
        var maps = GetMaps(args.Settings);
        if (maps.Count == 0)
            return;

        args.Min = Math.Max(args.Min, maps.Min(map => map.MinPlayers));
    }

    [SubscribeLocalEvent]
    private void OnCanStart(Entity<KsDeathmatchComponent> entity, ref KsMinigameCanStartEvent args)
    {
        if (!ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>().Any())
        {
            args.Cancelled = true;
            args.Reason = KsPopupMessage.Create(RefusedNoMaps);
            return;
        }

        foreach (var session in _lobbies.GetMemberSessions((entity, Comp<KsMinigameLobbyComponent>(entity))))
        {
            if (IsGhost(session))
                continue;

            args.Cancelled = true;
            args.Reason = KsPopupMessage.Create(RefusedNotGhost, ("name", session.Name));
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
}
