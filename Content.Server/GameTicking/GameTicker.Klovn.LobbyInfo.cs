using System.Linq;
using System.Text;
using Content.Server.Station.Components;
using Content.Shared._KS14.Lobby;
using Content.Shared.GameTicking;

namespace Content.Server.GameTicking
{
    // KS14: lobby server info sent unformatted, so the client formats it in its own language.
    public sealed partial class GameTicker
    {
        private KsLobbyInfo? KsGetLobbyInfo()
        {
            var preset = CurrentPreset ?? Preset;
            if (preset == null)
                return null;

            var readyCount = _playerGameStatuses.Values.Count(x => x == PlayerGameStatus.ReadyToPlay);

            var stationNames = new StringBuilder();
            var query = EntityQueryEnumerator<StationJobsComponent, StationSpawningComponent, MetaDataComponent>();
            var foundOne = false;

            while (query.MoveNext(out _, out _, out var meta))
            {
                foundOne = true;
                if (stationNames.Length > 0)
                    stationNames.Append('\n');

                stationNames.Append(meta.EntityName);
            }

            var mapName = foundOne ? stationNames.ToString() : _gameMapManager.GetSelectedMap()?.MapName;

            return new KsLobbyInfo(
                RoundId,
                _playerManager.PlayerCount,
                RunLevel == GameRunLevel.PreRoundLobby ? readyCount : null,
                mapName,
                Decoy == null ? preset.ModeTitle : Decoy.ModeTitle,
                Decoy == null ? preset.Description : Decoy.Description);
        }
    }
}
