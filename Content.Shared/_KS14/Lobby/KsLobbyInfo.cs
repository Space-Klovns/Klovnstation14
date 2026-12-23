using Robust.Shared.Localization;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Lobby;

/// <summary>
///     The lobby's server info, sent unformatted so each client writes it in its own language.
///     Formatting it on the server would use the server's culture for every player.
/// </summary>
/// <param name="RoundId">The round number.</param>
/// <param name="PlayerCount">How many players are connected.</param>
/// <param name="ReadyCount">How many are ready, or null once the round has started.</param>
/// <param name="MapName">The station or map name, or null while no map is selected.</param>
/// <param name="ModeTitleId">Locale id of the game mode's title.</param>
/// <param name="DescriptionId">Locale id of the game mode's description.</param>
[Serializable, NetSerializable]
public sealed record KsLobbyInfo(
    int RoundId,
    int PlayerCount,
    int? ReadyCount,
    string? MapName,
    string ModeTitleId,
    string DescriptionId)
{
    /// <summary>
    ///     Formats the info in <paramref name="localizationManager"/>'s current culture, with the same messages the
    ///     server used to format it with.
    /// </summary>
    public string Format(ILocalizationManager localizationManager)
    {
        return localizationManager.GetString(
            ReadyCount == null ? "game-ticker-get-info-text" : "game-ticker-get-info-preround-text",
            ("roundId", RoundId),
            ("playerCount", PlayerCount),
            ("readyCount", ReadyCount ?? 0),
            ("mapName", MapName ?? localizationManager.GetString("game-ticker-no-map-selected")),
            ("gmTitle", localizationManager.GetString(ModeTitleId)),
            ("desc", localizationManager.GetString(DescriptionId)));
    }
}
