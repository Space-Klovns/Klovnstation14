using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Player;

namespace Content.Shared.Weapons.Reflect;

public sealed partial class ReflectSystem
{
    /// <summary>
    ///     The sound and popup of a reflected shot, for everyone who can see it. Only the client that predicts the shot runs
    ///         this, if any does: an NPC's or a turret's shot, and one reflected already, are the server's alone.
    /// </summary>
    /// <param name="reflectorUid">What the shot was turned away by.</param>
    /// <param name="predictingUid">Whoever's client predicts the shot, and so plays the sound itself.</param>
    /// <param name="isFirstTime">On a client, whether this is the first time it predicts it.</param>
    private void KsPlayReflected(ReflectComponent reflect, EntityUid reflectorUid, EntityUid? predictingUid, bool isFirstTime)
    {
        // The server's is matched to the one the predicting client showed, or shown there if that one could not be.
        _popup.PopupEntity(KsPopupMessage.Create("reflect-shot"), reflectorUid);

        if (_netManager.IsServer)
        {
            var filter = Filter.Pvs(reflectorUid, entityManager: EntityManager);
            if (predictingUid is { } excludedUid)
                filter.RemoveWhereAttachedEntity(attachedUid => attachedUid == excludedUid);

            _audio.PlayEntity(reflect.SoundOnReflect, filter, reflectorUid, recordReplay: true);
        }
        else if (isFirstTime)
        {
            _audio.PlayEntity(reflect.SoundOnReflect, Filter.Local(), reflectorUid, recordReplay: false);
        }
    }
}
