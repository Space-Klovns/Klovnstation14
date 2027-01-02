using Content.Shared._KS14.Hallucinations.Kinds;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;

namespace Content.Client._KS14.Hallucinations;

/// <summary>
///     The sounds only this player hears.
/// </summary>
public sealed partial class KsSoundHallucinationSystem : EntitySystem
{
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private KsHallucinationPlacementSystem _placementSystem = default!;
    [Dependency] private KsPrivateHallucinationSystem _privateHallucinationSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    [SubscribeLocalEvent]
    private void OnPlaySound(ref KsPlayHallucinationEvent<KsSoundHallucination> args)
    {
        if (_playerManager.LocalEntity is not { } playerUid)
            return;

        if (args.Kind.Placement is not { } placement)
            Play(args.Kind.Sound, playerUid);
        else if (_placementSystem.TryFindPosition(playerUid, placement, out var coordinates))
            Play(args.Kind.Sound, playerUid, coordinates);
    }

    /// <summary>
    ///     Plays a sound on this client alone, without a position if there are no <paramref name="coordinates"/>.
    /// </summary>
    public void Play(SoundSpecifier sound, EntityUid playerUid, EntityCoordinates? coordinates = null)
    {
        var audio = coordinates is { } position
            ? _audioSystem.PlayStatic(sound, playerUid, position)
            : _audioSystem.PlayGlobal(sound, playerUid);

        if (audio is { } playing)
            _privateHallucinationSystem.Track(playing.Entity, playerUid);
    }
}
