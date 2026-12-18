using System.Globalization;
using System.Linq;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Network;
using Robust.Shared.Random;

namespace Content.Server._KS14.Minigames;

/// <summary>
///     A lobby's options: what the type offers, validating a pick, dropping picks a host change made invalid,
///         turning "random" into concrete values at start, and the player limits.
/// </summary>
public sealed partial class KsMinigameOptionsSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;

    public const string PlayerLimitOption = "player-limit";
    private static readonly LocId PlayerLimitLabel = "ks-minigames-option-player-limit";
    private static readonly LocId NoLimitName = "ks-minigames-player-limit-none";
    private static readonly LocId LimitName = "ks-minigames-player-limit-value";

    public List<KsMinigameOption> GetOptions(Entity<KsMinigameLobbyComponent> lobby)
    {
        var ev = new KsGetMinigameOptionsEvent(lobby.Comp.Settings, new List<KsMinigameOption>());
        RaiseLocalEvent(lobby, ref ev);

        var prototype = ProtoMan.Index(lobby.Comp.Minigame);
        if (prototype.PlayerLimits.Count > 0)
        {
            // First choice is "no limit", so an unset setting and ResolveRandoms both mean unlimited.
            var choices = new List<KsMinigameChoice> { new("0", NoLimitName) };
            foreach (var limit in prototype.PlayerLimits)
            {
                if (limit >= prototype.MinPlayers)
                    choices.Add(new KsMinigameChoice(limit.ToString(CultureInfo.InvariantCulture), LimitName));
            }

            ev.Options.Insert(0, new KsMinigameOption(PlayerLimitOption, PlayerLimitLabel, KsMinigameOptionScope.Host, choices,
                AllowRandom: false));
        }

        return ev.Options;
    }

    public (int Min, int Max) GetLimits(Entity<KsMinigameLobbyComponent> lobby)
    {
        var prototype = ProtoMan.Index(lobby.Comp.Minigame);
        var ev = new KsGetMinigamePlayerLimitsEvent(lobby.Comp.Settings, prototype.MinPlayers, prototype.MaxPlayers);
        RaiseLocalEvent(lobby, ref ev);

        // The host's player-limit cap; "0" (no limit) and a missing value leave the maximum as it is.
        if (GetSetting(lobby, PlayerLimitOption) is { } text
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var cap)
            && cap > 0)
            ev.Max = Math.Min(ev.Max, cap);

        return (ev.Min, ev.Max);
    }

    /// <summary>The chosen host-scope value, or null while it is random (before the game starts).</summary>
    public string? GetSetting(Entity<KsMinigameLobbyComponent> lobby, string optionId)
        => lobby.Comp.Settings.GetValueOrDefault(optionId);

    /// <summary>The member's chosen player-scope value, or null while it is random (before the game starts).</summary>
    public string? GetChoice(Entity<KsMinigameLobbyComponent> lobby, NetUserId user, string optionId)
        => lobby.Comp.Choices.GetValueOrDefault(user)?.GetValueOrDefault(optionId);

    /// <summary>Sets a host option; null means random. Refused if the player limits would then not fit the members.</summary>
    public KsPopupMessage? SetSetting(Entity<KsMinigameLobbyComponent> lobby, string optionId, string? value)
    {
        var option = GetOptions(lobby).Find(candidate => candidate.Id == optionId);
        if (Validate(option, KsMinigameOptionScope.Host, value) is { } refusal)
            return refusal;

        var settings = lobby.Comp.Settings;
        var hadOld = settings.Remove(optionId, out var old);
        if (value != null)
            settings[optionId] = value;

        if (lobby.Comp.Members.Count > GetLimits(lobby).Max)
        {
            settings.Remove(optionId);
            if (hadOld)
                settings[optionId] = old!;
            return KsMinigameRefusals.LimitExceeded;
        }

        Revalidate(lobby);
        return null;
    }

    public KsPopupMessage? SetChoice(Entity<KsMinigameLobbyComponent> lobby, NetUserId user, string optionId, string? value)
    {
        var option = GetOptions(lobby).Find(candidate => candidate.Id == optionId);
        if (Validate(option, KsMinigameOptionScope.Player, value) is { } refusal)
            return refusal;

        var choices = lobby.Comp.Choices[user];
        if (value == null)
            choices.Remove(optionId);
        else
            choices[optionId] = value;
        return null;
    }

    /// <summary>Replaces every unset option with a concrete value. Call once, as the game starts.</summary>
    public void ResolveRandoms(Entity<KsMinigameLobbyComponent> lobby)
    {
        // Host options first, one at a time: which options exist can depend on the ones already chosen.
        while (GetOptions(lobby).Find(option => option.Scope == KsMinigameOptionScope.Host
                                                && option.Choices.Count > 0
                                                && !lobby.Comp.Settings.ContainsKey(option.Id)) is { } unset)
        {
            lobby.Comp.Settings[unset.Id] = Pick(unset);
        }

        var playerOptions = GetOptions(lobby).FindAll(option => option.Scope == KsMinigameOptionScope.Player);
        foreach (var choices in lobby.Comp.Choices.Values)
        {
            foreach (var option in playerOptions)
            {
                if (option.Choices.Count > 0)
                    choices.TryAdd(option.Id, Pick(option));
            }
        }
    }

    private string Pick(KsMinigameOption option)
        => option.AllowRandom ? _random.Pick(option.Choices).Value : option.Choices[0].Value;

    private static KsPopupMessage? Validate(KsMinigameOption? option, KsMinigameOptionScope scope, string? value)
    {
        if (option == null || option.Scope != scope)
            return KsMinigameRefusals.UnknownOption;
        if (value == null)
            return option.AllowRandom ? null : KsMinigameRefusals.InvalidValue;
        return option.Choices.Exists(choice => choice.Value == value) ? null : KsMinigameRefusals.InvalidValue;
    }

    /// <summary>Drops every pick the current options no longer allow, so it becomes random again.</summary>
    private void Revalidate(Entity<KsMinigameLobbyComponent> lobby)
    {
        // Dropping one host pick can remove options that other picks depend on, so repeat until nothing changes.
        bool changed;
        do
        {
            var options = GetOptions(lobby);
            changed = lobby.Comp.Settings.Keys.ToList().Exists(id => DropIfInvalid(lobby.Comp.Settings, id, options, KsMinigameOptionScope.Host));
        } while (changed);

        var playerOptions = GetOptions(lobby);
        foreach (var choices in lobby.Comp.Choices.Values)
        {
            foreach (var id in choices.Keys.ToList())
                DropIfInvalid(choices, id, playerOptions, KsMinigameOptionScope.Player);
        }
    }

    private static bool DropIfInvalid(
        Dictionary<string, string> picks,
        string optionId,
        List<KsMinigameOption> options,
        KsMinigameOptionScope scope)
    {
        var option = options.Find(candidate => candidate.Id == optionId && candidate.Scope == scope);
        if (option != null && option.Choices.Exists(choice => choice.Value == picks[optionId]))
            return false;

        picks.Remove(optionId);
        return true;
    }
}
