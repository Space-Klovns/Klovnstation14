using System.Linq;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared.Administration;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames;

// Building what one viewer's window shows.
public sealed partial class KsMinigamesUiSystem
{
    public KsMinigamesEuiState BuildState(ICommonSession viewer)
    {
        var types = ProtoMan.EnumeratePrototypes<KsMinigamePrototype>()
            .OrderBy(prototype => prototype.ID, StringComparer.Ordinal)
            .Select(prototype => (ProtoId<KsMinigamePrototype>) prototype.ID)
            .ToList();

        var lobbies = _lobbies.GetLobbies();
        var entries = lobbies.Select(BuildEntry).ToList();
        var detail = _lobbies.TryGetLobbyOf(viewer.UserId, out var own) ? BuildDetail(own, viewer.UserId) : null;
        var cannotCreate = _lobbies.CanCreate(viewer)?.ToPayload(EntityManager);
        var createBlocks = new Dictionary<ProtoId<KsMinigamePrototype>, KsMinigameCreateBlock>();
        foreach (var typeId in types)
        {
            if (_lobbies.GetCreateBlock(viewer.UserId, ProtoMan.Index(typeId)) is { } block)
                createBlocks.Add(typeId, block);
        }

        var isAdmin = _adminManager.HasAdminFlag(viewer, AdminFlags.Admin);
        return new KsMinigamesEuiState(types, entries, detail, cannotCreate, createBlocks, isAdmin);
    }

    private KsMinigameLobbyEntry BuildEntry(Entity<KsMinigameLobbyComponent> lobby)
    {
        var summary = new List<string>();
        foreach (var option in _options.GetOptions(lobby))
        {
            if (!option.ShowInBrowser || option.Scope != KsMinigameOptionScope.Host)
                continue;

            var value = _options.GetSetting(lobby, option.Id);
            var choice = option.Choices.Find(candidate => candidate.Value == value);
            summary.Add(choice?.Name ?? "ks-minigames-random");
        }

        return new KsMinigameLobbyEntry(
            lobby.Comp.Id,
            lobby.Comp.Minigame,
            GetName(lobby.Comp.Host),
            lobby.Comp.Members.Count,
            _options.GetLimits(lobby).Max,
            lobby.Comp.Phase,
            lobby.Comp.Locked,
            summary,
            lobby.Comp.Modifiers.Count);
    }

    private KsMinigameLobbyDetail BuildDetail(Entity<KsMinigameLobbyComponent> lobby, NetUserId viewer)
    {
        var (min, max) = _options.GetLimits(lobby);
        var options = _options.GetOptions(lobby)
            .Select(option => new KsMinigameOptionState(option, option.Scope == KsMinigameOptionScope.Host
                ? _options.GetSetting(lobby, option.Id)
                : _options.GetChoice(lobby, viewer, option.Id)))
            .ToList();
        var readyMembers = lobby.Comp.Ready;
        var members = lobby.Comp.Members
            .Select(user => new KsMinigameMemberEntry(user, GetName(user), new Dictionary<string, string>(lobby.Comp.Choices[user]), readyMembers.Contains(user)))
            .ToList();
        var cannotStart = lobby.Comp.Phase == KsMinigamePhase.Gathering ? _lobbies.CanStart(lobby) : null;

        return new KsMinigameLobbyDetail(
            lobby.Comp.Id,
            lobby.Comp.Minigame,
            lobby.Comp.Host,
            viewer,
            lobby.Comp.Phase,
            lobby.Comp.Locked,
            min,
            max,
            options,
            members,
            lobby.Comp.Status?.ToPayload(EntityManager),
            lobby.Comp.Result?.ToPayload(EntityManager),
            cannotStart?.ToPayload(EntityManager),
            lobby.Comp.StartAt,
            lobby.Comp.StartForced,
            new Dictionary<ProtoId<KsMinigameModifierPrototype>, float>(lobby.Comp.Modifiers));
    }

    /// <summary>Usernames are shown as they are, like tg's ckeys; they are not translated.</summary>
    private string GetName(NetUserId user)
        => _playerManager.TryGetSessionById(user, out var session) ? session.Name : user.UserId.ToString();
}
