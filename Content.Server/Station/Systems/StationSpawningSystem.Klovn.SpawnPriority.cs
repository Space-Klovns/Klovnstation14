using Content.Shared._KS14.CCVar;
using Content.Shared.Preferences;

namespace Content.Server.Station.Systems;

public sealed partial class StationSpawningSystem
{
    private string? _warnedForcedSpawnPriority;

    /// <summary>
    ///     The profile the spawners should see: the same, unless <see cref="KsCCVars.ForcedSpawnPriority"/> says to
    ///         spawn everyone by another priority. A forced priority is put on a copy, so what the player has saved
    ///         is never touched.
    /// </summary>
    public HumanoidCharacterProfile? KsApplyForcedSpawnPriority(HumanoidCharacterProfile? profile)
    {
        if (profile == null)
            return null;

        var forcedValue = _configurationManager.GetCVar(KsCCVars.ForcedSpawnPriority);
        if (string.IsNullOrWhiteSpace(forcedValue))
            return profile;

        if (!Enum.TryParse<SpawnPriorityPreference>(forcedValue, ignoreCase: true, out var forcedPriority) ||
            !Enum.IsDefined(forcedPriority))
        {
            if (_warnedForcedSpawnPriority != forcedValue)
            {
                Log.Warning($"{KsCCVars.ForcedSpawnPriority.Name} is '{forcedValue}', which isn't arrivals, cryosleep or none; ignoring it.");
                _warnedForcedSpawnPriority = forcedValue;
            }

            return profile;
        }

        return profile.SpawnPriority == forcedPriority
            ? profile
            : profile.WithSpawnPriorityPreference(forcedPriority);
    }
}
