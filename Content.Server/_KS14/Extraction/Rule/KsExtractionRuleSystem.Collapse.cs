using Content.Server._KS14.Extraction.Deployment;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Ghost;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Collections;
using Robust.Shared.Map;

namespace Content.Server._KS14.Extraction.Rule;

/// <summary>
///     The end of a raid: the purge that kills whoever stayed, and taking every player off the map before it is
///         deleted, so nobody is lost with it.
/// </summary>
public sealed partial class KsExtractionRuleSystem
{
    [Dependency] private DamageableSystem _damageableSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private GhostSystem _ghostSystem = default!;
    [Dependency] private MindSystem _mindSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;

    // Transient work lists: what is acted on is collected first, as acting moves it off the map being walked.
    private readonly List<EntityUid> _evacuatingBodies = new();
    private readonly List<EntityUid> _evacuatingGhosts = new();

    /// <summary>
    ///     One hit of the purge, on every living mob on the raid map.
    /// </summary>
    private void ApplyPurgeDamage(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.RaidMapUid is not { } mapUid || rule.Comp.PurgeDamage.Empty)
            return;

        var query = EntityQueryEnumerator<MobStateComponent, DamageableComponent, TransformComponent>();
        while (query.MoveNext(out var mobUid, out var mobState, out var damageable, out var xform))
        {
            if (xform.MapUid != mapUid || _mobStateSystem.IsDead(mobUid, mobState))
                continue;

            _damageableSystem.TryChangeDamage((mobUid, damageable), rule.Comp.PurgeDamage, ignoreResistances: true, interruptsDoAfters: true);
        }
    }

    /// <summary>
    ///     Takes every mind off the raid map, to a return point: a body with a mind is killed if it still lives (the
    ///         map is about to go, and dying is what starts its player's respawn timer) and its mind put in a ghost
    ///         there; a ghost already on the map is moved there.
    /// </summary>
    private void Evacuate(EntityUid mapUid)
    {
        if (!TryPickReturnPoint(out var destination))
            destination = GameTicker.GetObserverSpawnPoint();

        _evacuatingBodies.Clear();
        _evacuatingGhosts.Clear();

        // All, not only unpaused: nothing may be left on a map about to be deleted.
        var mindQuery = AllEntityQuery<MindContainerComponent, TransformComponent>();
        while (mindQuery.MoveNext(out var uid, out var mindContainer, out var xform))
        {
            if (xform.MapUid != mapUid)
                continue;

            if (_ghostQuery.HasComp(uid))
                _evacuatingGhosts.Add(uid);
            else if (mindContainer.HasMind)
                _evacuatingBodies.Add(uid);
        }

        foreach (var bodyUid in _evacuatingBodies)
        {
            if (!_mindSystem.TryGetMind(bodyUid, out var mindId, out var mind))
                continue;

            if (_mobStateQuery.TryComp(bodyUid, out var mobState) && !_mobStateSystem.IsDead(bodyUid, mobState))
                _mobStateSystem.ChangeMobState(bodyUid, MobState.Dead, mobState);

            // As when a body is deleted: a player looking on from elsewhere stays where they are, for good.
            if (mind.VisitingEntity is { } visitingUid && visitingUid != bodyUid && !TerminatingOrDeleted(visitingUid))
            {
                _mindSystem.TransferTo(mindId, visitingUid, mind: mind);
                if (_ghostQuery.TryComp(visitingUid, out var visitingGhost))
                    _ghostSystem.SetCanReturnToBody((visitingUid, visitingGhost), false);

                // A ghost on the raid map was collected with the rest.
                continue;
            }

            _ghostSystem.SpawnGhost((mindId, mind), destination, canReturn: false);
        }

        foreach (var ghostUid in _evacuatingGhosts)
        {
            if (!TerminatingOrDeleted(ghostUid))
                _transformSystem.SetCoordinates(ghostUid, destination);
        }

        _evacuatingBodies.Clear();
        _evacuatingGhosts.Clear();
    }

    /// <summary>
    ///     A return point at random, from those not on a raid map.
    /// </summary>
    public bool TryPickReturnPoint(out EntityCoordinates coordinates)
    {
        coordinates = default;

        var candidates = new ValueList<EntityCoordinates>();
        var query = EntityQueryEnumerator<KsRaidReturnPointComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapUid is not { } mapUid || _raidMapQuery.HasComp(mapUid))
                continue;

            candidates.Add(xform.Coordinates);
        }

        if (candidates.Count == 0)
            return false;

        coordinates = candidates[RobustRandom.Next(candidates.Count)];
        return true;
    }
}
