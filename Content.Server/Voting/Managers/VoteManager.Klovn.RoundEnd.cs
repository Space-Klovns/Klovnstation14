using System.Collections.Generic;
using System.Linq;
using Content.Server.GameTicking.Presets;
using Content.Shared._KS14.CCVar;
using Content.Shared.CCVar;
using Robust.Shared.Prototypes;

namespace Content.Server.Voting.Managers;

// The automatic next-gamemode vote that runs between the end of a round and the lobby.
public sealed partial class VoteManager
{
    /// <summary>
    ///     The vote ends this long before the restart, so its result is applied while the round is still ending.
    /// </summary>
    private static readonly TimeSpan KsRoundEndVoteMargin = TimeSpan.FromSeconds(3);

    /// <summary>
    ///     The latest next-gamemode vote, whoever started it.
    /// </summary>
    private IVoteHandle? _ksPresetVote;

    /// <summary>
    ///     The game presets an admin forced for the next round-end vote, or null for the default set.
    /// </summary>
    private List<ProtoId<GamePresetPrototype>>? _ksForcedRoundEndPresets;

    private static readonly TimeSpan KsRoundEndVoteMinimum = TimeSpan.FromSeconds(5);

    public bool KsTryStartRoundEndPresetVote(TimeSpan untilRestart)
    {
        if (!_cfg.GetCVar(KsCCVars.VoteRoundEndPresetEnabled) || !_cfg.GetCVar(CCVars.VotePresetEnabled))
            return false;

        // One vote of this kind at a time: an admin or player may have called it already.
        if (_ksPresetVote is { Finished: false })
            return false;

        var duration = TimeSpan.FromSeconds(_cfg.GetCVar(KsCCVars.VoteRoundEndPresetDuration));
        duration = TimeSpan.FromTicks(Math.Min(duration.Ticks, (untilRestart - KsRoundEndVoteMargin).Ticks));
        if (duration < KsRoundEndVoteMinimum)
            return false;

        List<KeyValuePair<string, string>>? forcedPresets = null;
        if (_ksForcedRoundEndPresets is { Count: > 0 } forced)
        {
            forcedPresets = new List<KeyValuePair<string, string>>(forced.Count);
            foreach (var presetId in forced)
            {
                if (_prototypeManager.TryIndex(presetId, out GamePresetPrototype? preset))
                    forcedPresets.Add(new KeyValuePair<string, string>(preset.ID, preset.ModeTitle));
            }
        }

        if (forcedPresets is { Count: 0 })
            forcedPresets = null;

        if (forcedPresets is null && GetGamePresets().Count == 0)
            return false;

        CreatePresetVote(initiator: null, duration, keepPresetWithoutVotes: true, presetsOverride: forcedPresets);
        _ksForcedRoundEndPresets = null;
        return true;
    }

    public void KsSetNextRoundEndPresets(IReadOnlyList<ProtoId<GamePresetPrototype>> presets)
    {
        _ksForcedRoundEndPresets = presets.Count == 0 ? null : presets.ToList();
    }

    public void KsClearNextRoundEndPresets()
    {
        _ksForcedRoundEndPresets = null;
    }
}
