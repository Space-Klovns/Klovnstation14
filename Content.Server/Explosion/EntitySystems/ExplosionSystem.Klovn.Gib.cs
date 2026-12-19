using Content.Shared.Body;
using Content.Shared.Explosion;
using Content.Shared.Gibbing;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    [Dependency] private GibbingSystem _ksGibbingSystem = default!;

    /// <summary>
    ///     Gibs <paramref name="uid"/> if it is a body within <see cref="ExplosionPrototype.KsGibRadius"/> of where an
    ///         explosion of type <paramref name="explosionId"/> went off. Returns whether it did.
    /// </summary>
    private bool KsTryGibAtCentre(EntityUid uid, MapCoordinates epicenter, ProtoId<ExplosionPrototype> explosionId)
    {
        if (!ProtoMan.TryIndex(explosionId, out var explosionPrototype) || explosionPrototype.KsGibRadius <= 0f)
            return false;

        if (!HasComp<BodyComponent>(uid) || TerminatingOrDeleted(uid))
            return false;

        var position = _transformSystem.GetMapCoordinates(uid);
        if (position.MapId != epicenter.MapId || (position.Position - epicenter.Position).Length() > explosionPrototype.KsGibRadius)
            return false;

        _ksGibbingSystem.Gib(uid);
        return true;
    }
}
