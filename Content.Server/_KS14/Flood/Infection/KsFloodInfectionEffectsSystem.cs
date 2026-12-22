using Content.Shared._KS14.BloodSpray;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Body.Components;
using Content.Shared.Jittering;
using Content.Shared.StatusEffect;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// What onlookers see and hear of an infector feeding: every bite, and a conversion that grows more violent as it nears
/// its end.
/// </summary>
public sealed partial class KsFloodInfectionEffectsSystem : EntitySystem
{
    [Dependency] private BloodSpraySystem _bloodSpraySystem = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;
    [Dependency] private EntityQuery<BloodstreamComponent> _bloodstreamQuery = default!;

    private static readonly ProtoId<StatusEffectPrototype> JitterEffect = "Jitter";

    /// <summary>
    /// Shows a bite that hurts a living host.
    /// </summary>
    public void PlayLivingBite(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        _audioSystem.PlayPvs(entity.Comp.BiteSound, hostUid);
        _jitteringSystem.DoJitter(hostUid, entity.Comp.BiteJitterTime, refresh: true, entity.Comp.JitterAmplitude,
            entity.Comp.JitterFrequency);

        // The bite's own damage is blunt, which bleeds too little to spray.
        if (_bloodstreamQuery.TryComp(hostUid, out var bloodstreamComponent))
            _bloodSpraySystem.HandleBleedEffects((hostUid, bloodstreamComponent), entity.Comp.BiteBloodSpray,
                _random.NextAngle().ToVec());
    }

    /// <summary>
    /// Shows a bite that only marks how far along a conversion is.
    /// </summary>
    public void PlayConversionBite(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid, float progress)
    {
        _audioSystem.PlayPvs(entity.Comp.BiteSound, hostUid);
        JitterCorpse(entity, hostUid, progress);
    }

    /// <summary>
    /// Has a corpse jitter as violently as its conversion is far along, from 0 to 1.
    /// </summary>
    public void JitterCorpse(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid, float progress)
        => _jitteringSystem.DoJitter(hostUid, entity.Comp.ConversionTime, refresh: true,
            MathHelper.Lerp(entity.Comp.JitterAmplitude, entity.Comp.ConversionJitterAmplitude, progress),
            entity.Comp.JitterFrequency, forceValueChange: true);

    public void StopJitter(EntityUid hostUid)
        => _statusEffectsSystem.TryRemoveStatusEffect(hostUid, JitterEffect);

    /// <summary>
    /// Plays a host tearing open into a new form. It is about to be deleted, so the sound is left where it lies.
    /// </summary>
    public void PlayConverted(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
        => _audioSystem.PlayPvs(entity.Comp.ConvertedSound, Transform(hostUid).Coordinates);

    public void PlayReanimated(Entity<KsFloodInfectorComponent> entity, EntityUid formUid)
        => _audioSystem.PlayPvs(entity.Comp.ReanimateSound, formUid);
}
