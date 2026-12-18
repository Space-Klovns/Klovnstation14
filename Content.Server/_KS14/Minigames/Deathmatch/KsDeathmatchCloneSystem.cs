using Robust.Shared.Map;
using Content.Server.Preferences.Managers;
using Content.Server.Station.Systems;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Content.Shared.Station;
using Robust.Shared.Player;

namespace Content.Server._KS14.Minigames.Deathmatch;

/// <summary>Makes a player's clone for an arena: their character, with the loadout's gear and no job.</summary>
public sealed partial class KsDeathmatchCloneSystem : EntitySystem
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
    ///     The profile a clone is made from: the same one, unless its species cannot live in an arena's air, which
    ///         become the configured fallback species with the character's name.
    /// </summary>
    public HumanoidCharacterProfile ApplySpeciesFallback(HumanoidCharacterProfile profile)
    {
        var config = ProtoMan.Index(KsDeathmatchConfigPrototype.DefaultId);
        if (!config.ReplacedSpecies.Contains(profile.Species))
            return profile;

        return HumanoidCharacterProfile.DefaultWithSpecies(config.FallbackSpecies, profile.Sex == Sex.Unsexed ? Sex.Male : profile.Sex)
            .WithName(profile.Name);
    }

    /// <summary>Spawns the player's clone at <paramref name="coordinates"/>, equipped with the loadout.</summary>
    public EntityUid Spawn(HumanoidCharacterProfile profile, KsDeathmatchLoadoutPrototype loadout, EntityCoordinates coordinates)
    {
        var clone = _stationSpawning.SpawnPlayerMob(coordinates, job: null, ApplySpeciesFallback(profile), station: null);
        _sharedStationSpawning.EquipStartingGear(clone, loadout.Gear);
        return clone;
    }
}
