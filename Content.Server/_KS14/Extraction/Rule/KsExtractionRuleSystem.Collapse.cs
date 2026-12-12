using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Events;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Shared._KS14.Extraction.Deployment;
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
    private readonly List<EntityUid> _purgeTargets = new();

    /// <summary>
    ///     One hit of the purge, on every living mob on the raid map that it has reached (<see cref="KsRaidGetPurgeReachEvent"/>).
    /// </summary>
    private void ApplyPurgeDamage(Entity<KsExtractionRuleComponent> rule)
    {
        if (rule.Comp.RaidMapUid is not { } mapUid || rule.Comp.PurgeDamage.Empty)
            return;

        // Collected first: a death can spawn or delete mobs (a split, a gib), which must not happen mid-walk.
        var reachEv = new KsRaidGetPurgeReachEvent(mapUid);
        RaiseLocalEvent(ref reachEv);
        if (reachEv.Limited && reachEv.Radius <= 0f)
            return;

        var radiusSquared = reachEv.Radius * reachEv.Radius;
        _purgeTargets.Clear();
        var query = EntityQueryEnumerator<MobStateComponent, DamageableComponent, TransformComponent>();
        while (query.MoveNext(out var mobUid, out var mobStateComponent, out _, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid || _mobStateSystem.IsDead(mobUid, component: mobStateComponent))
                continue;

            if (reachEv.Limited
                && !float.IsPositiveInfinity(reachEv.Radius)
                && (_transformSystem.GetWorldPosition(transformComponent) - reachEv.Origin).LengthSquared() > radiusSquared)
                continue;

            _purgeTargets.Add(mobUid);
        }

        foreach (var mobUid in _purgeTargets)
        {
            // An earlier one's death may have taken this one with it.
            if (TerminatingOrDeleted(mobUid))
                continue;

            _damageableSystem.TryChangeDamage(mobUid, rule.Comp.PurgeDamage, ignoreResistances: true, interruptsDoAfters: true);
        }

        _purgeTargets.Clear();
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
        while (mindQuery.MoveNext(out var uid, out var mindContainerComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != mapUid)
                continue;

            if (_ghostQuery.HasComp(uid))
                _evacuatingGhosts.Add(uid);
            // A mob only visited holds no mind of its own, so it is not taken for a body: its visitor goes back to
            // their own body when it is deleted with the map (KsRaidCollapseTest.VisitorGoesBackToTheirOwnBody).
            else if (mindContainerComponent.HasMind)
                _evacuatingBodies.Add(uid);
        }

        foreach (var bodyUid in _evacuatingBodies)
        {
            if (!_mindSystem.TryGetMind(bodyUid, out var mindId, out var mindComponent))
                continue;

            if (_mobStateQuery.TryComp(bodyUid, out var mobStateComponent) && !_mobStateSystem.IsDead(bodyUid, component: mobStateComponent))
                _mobStateSystem.ChangeMobState(bodyUid, MobState.Dead, component: mobStateComponent);

            // As when a body is deleted: a player looking on from elsewhere stays where they are, for good.
            if (mindComponent.VisitingEntity is { } visitingUid && visitingUid != bodyUid && !TerminatingOrDeleted(visitingUid))
            {
                _mindSystem.TransferTo(mindId, visitingUid, mind: mindComponent);
                if (_ghostQuery.TryComp(visitingUid, out var visitingGhostComponent))
                    _ghostSystem.SetCanReturnToBody((visitingUid, visitingGhostComponent), false);

                // A ghost on the raid map was collected with the rest.
                continue;
            }

            _ghostSystem.SpawnGhost((mindId, mindComponent), spawnPosition: destination, canReturn: false);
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
    ///     Where a returning contractor lands, at random: a return point not on a raid map, or, with none placed, a
    ///         deploy pad not on one (where they left from).
    /// </summary>
    public bool TryPickReturnPoint(out EntityCoordinates coordinates)
    {
        coordinates = default;

        var candidates = new ValueList<EntityCoordinates>();
        CollectReturnCandidates(ref candidates);

        if (candidates.Count == 0)
            return false;

        coordinates = candidates[RobustRandom.Next(candidates.Count)];
        return true;
    }

    private void CollectReturnCandidates(ref ValueList<EntityCoordinates> candidates)
    {
        var pointQuery = EntityQueryEnumerator<KsRaidReturnPointComponent, TransformComponent>();
        while (pointQuery.MoveNext(out _, out _, out var pointTransformComponent))
        {
            if (!IsOffRaidMap(pointTransformComponent))
                continue;

            candidates.Add(pointTransformComponent.Coordinates);
        }

        if (candidates.Count > 0)
            return;

        var padQuery = EntityQueryEnumerator<KsRaidDeployPadComponent, TransformComponent>();
        while (padQuery.MoveNext(out _, out _, out var padTransformComponent))
        {
            if (!IsOffRaidMap(padTransformComponent))
                continue;

            candidates.Add(padTransformComponent.Coordinates);
        }
    }

    private bool IsOffRaidMap(TransformComponent transformComponent)
    {
        return transformComponent.MapUid is { } mapUid && !_raidMapQuery.HasComp(mapUid);
    }

    /// <summary>
    ///     A raid that opens with nowhere to send a returning contractor tells the admins once, so they can place a
    ///         return point. Draws no random numbers.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidStartedWarnNoReturn(ref KsRaidStartedEvent args)
    {
        if (!RuleQuery.TryComp(args.RuleUid, out var component))
            return;

        var candidates = new ValueList<EntityCoordinates>();
        CollectReturnCandidates(ref candidates);
        if (candidates.Count > 0)
            return;

        component.NoReturnAlerts++;
        _chatManager.SendAdminAlert(Loc.GetString("ks-extraction-admin-no-return-point"));
    }
}
