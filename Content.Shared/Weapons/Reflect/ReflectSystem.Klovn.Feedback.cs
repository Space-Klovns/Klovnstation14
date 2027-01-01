using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Audio;
using Robust.Shared.Player;

namespace Content.Shared.Weapons.Reflect;

public sealed partial class ReflectSystem
{
    /// <summary>
    ///     The sound and popup of a reflected projectile. Whoever's client keeps its own copy of the shot is told of its
    ///         reflections by the shot, and everyone else as of any other.
    /// </summary>
    private void KsPlayProjectileReflected(ReflectComponent reflect, EntityUid reflectorUid, EntityUid projectileUid)
    {
        if (!_ksPredictedSpawnSystem.TryShareReflection(projectileUid, reflectorUid, reflect.SoundOnReflect, out var userUid))
        {
            KsPlayReflected(reflect, reflectorUid, _ksPredictedSpawnSystem.GetHitPredictingUser(projectileUid), _ksPredictedSpawnSystem.IsFirstTimePredicted(projectileUid));
            return;
        }

        if (!_netManager.IsServer)
            return;

        var filter = KsGetObservers(reflectorUid, userUid);
        _popup.PopupEntity(KsPopupMessage.Create("reflect-shot"), reflectorUid, filter, recordReplay: true);
        _audio.PlayEntity(reflect.SoundOnReflect, filter, reflectorUid, recordReplay: true);
    }

    /// <summary>
    ///     The sound and popup of a reflected shot, for everyone who can see it. Only the client that predicts the shot runs
    ///         this, if any does: an NPC's or a turret's shot is the server's alone.
    /// </summary>
    /// <param name="reflectorUid">What the shot was turned away by.</param>
    /// <param name="predictingUid">Whoever's client predicts the shot, and so plays the sound itself.</param>
    /// <param name="isFirstTime">On a client, whether this is the first time it predicts it.</param>
    private void KsPlayReflected(ReflectComponent reflect, EntityUid reflectorUid, EntityUid? predictingUid, bool isFirstTime)
    {
        // The server's is matched to the one the predicting client showed, or shown there if that one could not be.
        _popup.PopupEntity(KsPopupMessage.Create("reflect-shot"), reflectorUid);

        if (_netManager.IsServer)
            _audio.PlayEntity(reflect.SoundOnReflect, KsGetObservers(reflectorUid, predictingUid), reflectorUid, recordReplay: true);
        else if (isFirstTime)
            _audio.PlayEntity(reflect.SoundOnReflect, Filter.Local(), reflectorUid, recordReplay: false);
    }

    /// <summary>
    ///     Shows a reflection on this client alone.
    /// </summary>
    public void KsShowReflectedLocally(EntityUid reflectorUid, SoundSpecifier? sound)
    {
        if (TerminatingOrDeleted(reflectorUid))
            return;

        _popup.PopupEntity(KsPopupMessage.Create("reflect-shot"), reflectorUid);
        _audio.PlayEntity(sound, Filter.Local(), reflectorUid, recordReplay: false);
    }

    private Filter KsGetObservers(EntityUid reflectorUid, EntityUid? exceptUid)
    {
        var filter = Filter.Pvs(reflectorUid, entityManager: EntityManager);
        if (exceptUid is { } excludedUid)
            filter.RemoveWhereAttachedEntity(attachedUid => attachedUid == excludedUid);

        return filter;
    }
}
