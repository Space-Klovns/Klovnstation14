using Content.Server._KS14.ChatLine;
using Content.Shared._KS14.BloodSpray;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Body.Components;
using Content.Shared.Camera;
using Content.Shared.Effects;
using Content.Shared.IdentityManagement;
using Content.Shared.Jittering;
using Content.Shared.Popups;
using Content.Shared.StatusEffect;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// What the host and onlookers see and hear of an infector: the latch, every bite, and a conversion that grows more violent as it nears
/// its end.
/// </summary>
public sealed partial class KsFloodInfectionEffectsSystem : EntitySystem
{
    [Dependency] private BloodSpraySystem _bloodSpraySystem = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsChatLineSystem _chatLineSystem = default!;
    [Dependency] private SharedCameraRecoilSystem _cameraRecoilSystem = default!;
    [Dependency] private SharedColorFlashEffectSystem _colorFlashSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private StatusEffectsSystem _statusEffectsSystem = default!;
    [Dependency] private EntityQuery<BloodstreamComponent> _bloodstreamQuery = default!;

    private static readonly ProtoId<StatusEffectPrototype> JitterEffect = "Jitter";
    private static readonly Color HostLineColor = Color.FromHex("#FF4040");

    /// <summary>
    /// Tells a living host, unmistakably, that they are latched onto and how to get free.
    /// </summary>
    /// <param name="canResist">Whether the host is up, and so able to shake it off.</param>
    public void WarnHost(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid, bool canResist)
    {
        if (!_actorQuery.TryComp(hostUid, out var actorComponent))
            return;

        _popupSystem.PopupEntity(
            KsPopupMessage.Create(canResist ? "ks-flood-latched" : "ks-flood-latched-helpless"),
            hostUid, hostUid, PopupType.LargeCaution);
        _chatLineSystem.Send(Filter.SinglePlayer(actorComponent.PlayerSession),
            KsPopupMessage.Create(canResist ? "ks-flood-latched-line" : "ks-flood-latched-line-helpless"),
            HostLineColor);
        _audioSystem.PlayGlobal(entity.Comp.HostWarningSound, actorComponent.PlayerSession);
    }

    /// <summary>
    /// Shows everyone but the host that an infector has just latched on.
    /// </summary>
    public void PlayLatched(EntityUid hostUid)
    {
        _popupSystem.PopupEntity(
            KsPopupMessage.Create("ks-flood-latched-others", ("target", Identity.Entity(hostUid, EntityManager))),
            hostUid, Filter.Pvs(hostUid, entityManager: EntityManager).RemovePlayerByAttachedEntity(hostUid), recordReplay: true,
            PopupType.MediumCaution);
        Flash(hostUid);
    }

    private void Flash(EntityUid hostUid)
        => _colorFlashSystem.RaiseEffect(Color.Red, [hostUid], Filter.Pvs(hostUid, entityManager: EntityManager));

    /// <summary>
    /// Shows a bite that hurts a living host.
    /// </summary>
    public void PlayLivingBite(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        _audioSystem.PlayPvs(entity.Comp.BiteSound, hostUid);
        Flash(hostUid);
        if (_actorQuery.TryComp(hostUid, out var actorComponent))
        {
            RaiseNetworkEvent(new KsFloodBiteFeltEvent(), actorComponent.PlayerSession);
            _cameraRecoilSystem.KickCamera(hostUid, _random.NextAngle().ToVec() * entity.Comp.BiteCameraKick);
        }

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
