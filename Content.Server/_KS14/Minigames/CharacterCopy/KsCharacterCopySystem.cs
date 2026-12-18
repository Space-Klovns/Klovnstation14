using Content.Server.Preferences.Managers;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Minigames.CharacterCopy;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Content.Shared.Station;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames.CharacterCopy;

/// <summary>Makes a copy of a player's character: their profile, no job, optionally dressed in a starting gear.</summary>
public sealed partial class KsCharacterCopySystem : EntitySystem
{
    [Dependency] private IServerPreferencesManager _preferences = default!;
    [Dependency] private StationSpawningSystem _stationSpawning = default!;
    [Dependency] private SharedStationSpawningSystem _sharedStationSpawning = default!;

    /// <summary>The character the session has selected, or a random one when it has none.</summary>
    public HumanoidCharacterProfile GetProfile(ICommonSession session)
    {
        return _preferences.GetPreferencesOrNull(session.UserId)?.SelectedCharacter as HumanoidCharacterProfile
               ?? HumanoidCharacterProfile.Random();
    }

    /// <summary>
    ///     The profile a copy is made from: the same one, unless its species is one the rules replace, which becomes
    ///         the fallback species with the character's name.
    /// </summary>
    public HumanoidCharacterProfile ApplySpeciesFallback(HumanoidCharacterProfile profile, KsCharacterCopyRules rules)
    {
        if (rules.FallbackSpecies is not { } fallback || !rules.ReplacedSpecies.Contains(profile.Species))
            return profile;

        return HumanoidCharacterProfile.DefaultWithSpecies(fallback, profile.Sex == Sex.Unsexed ? Sex.Male : profile.Sex)
            .WithName(profile.Name);
    }

    /// <summary>Spawns a copy of the session's character at <paramref name="coordinates"/>, dressed in <paramref name="gear"/> if given.</summary>
    public EntityUid Spawn(ICommonSession session, EntityCoordinates coordinates, KsCharacterCopyRules rules, ProtoId<StartingGearPrototype>? gear = null)
    {
        var profile = ApplySpeciesFallback(GetProfile(session), rules);
        var copy = _stationSpawning.SpawnPlayerMob(coordinates, job: null, profile, station: null);
        if (gear is { } startingGear)
            _sharedStationSpawning.EquipStartingGear(copy, startingGear);

        return copy;
    }
}
