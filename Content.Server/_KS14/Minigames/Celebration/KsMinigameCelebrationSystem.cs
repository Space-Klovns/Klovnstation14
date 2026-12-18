using Content.Shared._KS14.Particles;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Minigames.Celebration;

/// <summary>The end-of-game flourish any minigame type may use: confetti over the winner and a fanfare for the players.</summary>
public sealed partial class KsMinigameCelebrationSystem : EntitySystem
{
    [Dependency] private KsSharedParticlesSystem _particles = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;

    private static readonly ProtoId<KsParticlesPrototype> Confetti = "KsConfetti";
    private static readonly SoundSpecifier Fanfare = new SoundCollectionSpecifier("KsMinigameFanfare");

    /// <summary>Confetti bursts over the winner, seen by everyone near; the fanfare plays to the given players.</summary>
    public void Celebrate(EntityUid winner, Filter players)
    {
        if (!TerminatingOrDeleted(winner))
            _particles.SpawnPvs(Confetti, Transform(winner).Coordinates);

        _audioSystem.PlayGlobal(Fanfare, players, recordReplay: true);
    }
}
