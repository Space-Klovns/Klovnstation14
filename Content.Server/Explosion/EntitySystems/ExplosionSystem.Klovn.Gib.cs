using Content.Shared.Body;
using Content.Shared.Database;
using Content.Shared.Explosion;
using Content.Shared.Gibbing;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    [Dependency] private GibbingSystem _ksGibbingSystem = default!;

    /// <summary>
    ///     Gibs <paramref name="uid"/> if it is a body within <see cref="ExplosionPrototype.KsGibRadius"/> metres of where
    ///         an explosion of type <paramref name="explosionId"/> went off. Returns whether the body is now gone.
    /// </summary>
    private bool KsTryGibAtCentre(EntityUid uid, MapCoordinates epicenter, ProtoId<ExplosionPrototype> explosionId, EntityUid? cause)
    {
        if (!ProtoMan.TryIndex(explosionId, out var explosionPrototype) || explosionPrototype.KsGibRadius <= 0f)
            return false;

        if (!HasComp<BodyComponent>(uid) || TerminatingOrDeleted(uid))
            return false;

        var position = _transformSystem.GetMapCoordinates(uid);
        var gibRadiusSquared = explosionPrototype.KsGibRadius * explosionPrototype.KsGibRadius;
        if (position.MapId != epicenter.MapId || (position.Position - epicenter.Position).LengthSquared() > gibRadiusSquared)
            return false;

        // The blast's own damage may have gibbed it already, and gibbing it again would double every effect.
        if (EntityManager.IsQueuedForDeletion(uid))
            return true;

        // Read before gibbing, which may take the player out of the body.
        var isPlayer = _actorQuery.HasComp(uid);
        var subject = ToPrettyString(uid);

        _ksGibbingSystem.Gib(uid);

        // Something may refuse to be destroyed, such as with godmode: the blast then treats it as any other.
        if (!EntityManager.IsQueuedForDeletion(uid))
            return false;

        if (isPlayer)
        {
            if (cause is not null)
                _adminLogger.Add(LogType.Gib, LogImpact.High, $"Explosion of {ToPrettyString(cause):actor} gibbed {subject:subject}");
            else
                _adminLogger.Add(LogType.Gib, LogImpact.High, $"Explosion at {epicenter:epicenter} gibbed {subject:subject}");
        }

        return true;
    }
}
