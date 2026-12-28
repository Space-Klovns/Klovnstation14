#nullable enable
using Content.Shared.CCVar;

namespace Content.IntegrationTests;

// Partial class containing test cvars
// This could probably be merged into the main file, but I'm keeping it separate to reduce
// conflicts for forks.
public static partial class PoolManager
{
    public static readonly (string cvar, string value)[] TestCvars =
    {
        // @formatter:off
        (CCVars.DatabaseSynchronous.Name,     "true"),
        (CCVars.DatabaseSqliteDelay.Name,     "0"),
        (CCVars.HolidaysEnabled.Name,         "false"),
        (CCVars.GameMap.Name,                 TestMap),
        (CCVars.AdminLogsQueueSendDelay.Name, "0"),
        /* (CCVars.NPCMaxUpdates.Name,           "999999"), */ // KS14: removed, the cvar is gone
        (CCVars.GameRoleTimers.Name,          "false"),
        (CCVars.GameRoleLoadoutTimers.Name,   "false"),
        (CCVars.GameRoleWhitelist.Name,       "false"),
        (CCVars.GridFill.Name,                "false"),
        (CCVars.PreloadGrids.Name,            "false"),
        (CCVars.ArrivalsShuttles.Name,        "false"),
        (CCVars.EmergencyShuttleEnabled.Name, "false"),
        (CCVars.ProcgenPreload.Name,          "false"),
        (CCVars.GatewayGeneratorEnabled.Name, "false"),
        (CCVars.GameDummyTicker.Name, "true"),
        (CCVars.GameLobbyEnabled.Name, "false"),
        (CCVars.ConfigPresetDevelopment.Name, "false"),
        (CCVars.AdminLogsEnabled.Name, "false"),
        (CCVars.AutosaveEnabled.Name, "false"),
        (CCVars.InteractionRateLimitCount.Name, "9999999"),
        (CCVars.InteractionRateLimitPeriod.Name, "0.1"),
        (CCVars.MovementMobPushing.Name, "false"),
        (CCVars.StorageLimit.Name, "1") /* KS14 */,
        (Content.Shared._KS14.CCVar.KsCCVars.NpcLightDetection.Name, "false") /* KS14: tests that want it turn it on, whatever the presets say */,
        (Content.Shared._KS14.CCVar.KsCCVars.AtmosPuddleVacuumDissipationRate.Name, "0") /* KS14: test maps are in space, so every test puddle would waste away; tests that want it turn it on */,
        (Content.Shared._KS14.CCVar.KsCCVars.AtmosPuddleExposedDissipationRate.Name, "0") /* KS14: likewise, for maps with air */,
        (Content.Shared._KS14.CCVar.KsCCVars.VoteRoundEndPresetEnabled.Name, "false") /* KS14: a vote opened by a round ending would linger in the pooled pair; its own test turns it on */,
        (Content.Shared._KS14.CCVar.KsCCVars.SpeczonesEnabled.Name, "false") /* KS14: every round started would load their maps, thousands of entities; their own tests turn them on */,
    };
}
