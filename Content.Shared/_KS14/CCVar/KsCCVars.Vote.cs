using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Whether the next-gamemode vote starts by itself when a round ends, before the lobby. Still needs
    ///         <c>vote.preset_enabled</c>, which gates every preset vote.
    /// </summary>
    public static readonly CVarDef<bool> VoteRoundEndPresetEnabled =
        CVarDef.Create("klovn.vote.round_end_preset_enabled", true, CVar.SERVERONLY);

    /// <summary>
    ///     Length in seconds of the automatic round-end gamemode vote. Shortened to end before the round restarts.
    /// </summary>
    public static readonly CVarDef<float> VoteRoundEndPresetDuration =
        CVarDef.Create("klovn.vote.round_end_preset_duration", 120f, CVar.SERVERONLY);
}
