using Content.Shared._KS14.Hallucinations;
using Content.Shared.Ghost;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Hallucinations;

/// <summary>
///     Decides which bodies are in a hallucination zone, and so have a <see cref="KsHallucinationVictimComponent"/>.
/// </summary>
/// <remarks>
///     Handlers only queue a body, as nothing may be moved or removed while it is changing maps.
///         <see cref="Update"/> then settles each queued body from how things actually are.
/// </remarks>
public sealed partial class KsHallucinationVictimSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private MetaDataSystem _metaDataSystem = default!;
    [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;
    [Dependency] private EntityQuery<GhostComponent> _ghostQuery = default!;
    [Dependency] private EntityQuery<KsHallucinationVictimComponent> _victimQuery = default!;
    [Dependency] private EntityQuery<KsHallucinationZoneComponent> _zoneQuery = default!;

    private readonly HashSet<EntityUid> _queued = new();
    private readonly List<EntityUid> _settling = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_queued.Count == 0)
            return;

        _settling.AddRange(_queued);
        _queued.Clear();

        foreach (var uid in _settling)
        {
            Settle(uid);
        }

        _settling.Clear();
    }

    private void Settle(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        var isVictim = _victimQuery.TryComp(uid, out var victimComponent);
        if (GetZoneProfile(Transform(uid).MapUid) is not { } profile)
        {
            if (isVictim)
                RemComp<KsHallucinationVictimComponent>(uid);

            return;
        }

        // Still in the zone: a body with no player keeps what it has, so that reconnecting resumes it.
        if (!_actorQuery.HasComp(uid) || _ghostQuery.HasComp(uid))
            return;

        if (isVictim)
        {
            if (victimComponent!.Profile == profile)
                return;

            // Moved between zones, so it starts over.
            RemComp<KsHallucinationVictimComponent>(uid);
        }

        var component = AddComp<KsHallucinationVictimComponent>(uid);
        component.Profile = profile;
        component.EnteredAt = _gameTiming.CurTime;
        _metaDataSystem.AddFlag(uid, MetaDataFlags.ExtraTransformEvents);
    }

    private ProtoId<KsHallucinationProfilePrototype>? GetZoneProfile(EntityUid? mapUid)
    {
        return _zoneQuery.TryComp(mapUid, out var zoneComponent) && zoneComponent.LifeStage <= ComponentLifeStage.Running
            ? zoneComponent.Profile
            : null;
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        // So that this body reports changing maps.
        _metaDataSystem.AddFlag(args.Entity, MetaDataFlags.ExtraTransformEvents);
        _queued.Add(args.Entity);
    }

    [SubscribeLocalEvent]
    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        // Refused while the body is still a victim.
        _metaDataSystem.RemoveFlag(args.Entity, MetaDataFlags.ExtraTransformEvents);
    }

    [SubscribeLocalEvent]
    private void OnActorMapChanged(Entity<ActorComponent> entity, ref MapUidChangedEvent args)
    {
        _queued.Add(entity.Owner);
    }

    [SubscribeLocalEvent]
    private void OnVictimMapChanged(Entity<KsHallucinationVictimComponent> entity, ref MapUidChangedEvent args)
    {
        _queued.Add(entity.Owner);
    }

    // Others add and remove this flag too, so its removal is refused for as long as we need it.

    [SubscribeLocalEvent]
    private void OnActorFlagRemoveAttempt(Entity<ActorComponent> entity, ref MetaFlagRemoveAttemptEvent args)
    {
        if (entity.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ToRemove &= ~MetaDataFlags.ExtraTransformEvents;
    }

    [SubscribeLocalEvent]
    private void OnVictimFlagRemoveAttempt(Entity<KsHallucinationVictimComponent> entity, ref MetaFlagRemoveAttemptEvent args)
    {
        if (entity.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ToRemove &= ~MetaDataFlags.ExtraTransformEvents;
    }

    [SubscribeLocalEvent]
    private void OnVictimShutdown(Entity<KsHallucinationVictimComponent> entity, ref ComponentShutdown args)
    {
        // Refused while a player is attached.
        if (!TerminatingOrDeleted(entity.Owner))
            _metaDataSystem.RemoveFlag(entity.Owner, MetaDataFlags.ExtraTransformEvents);
    }

    [SubscribeLocalEvent]
    private void OnZoneStartup(Entity<KsHallucinationZoneComponent> entity, ref ComponentStartup args)
    {
        foreach (var session in _playerManager.Sessions)
        {
            if (session.AttachedEntity is { } uid && Transform(uid).MapUid == entity.Owner)
                _queued.Add(uid);
        }
    }

    [SubscribeLocalEvent]
    private void OnZoneShutdown(Entity<KsHallucinationZoneComponent> entity, ref ComponentShutdown args)
    {
        var query = AllEntityQuery<KsHallucinationVictimComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == entity.Owner)
                _queued.Add(uid);
        }
    }
}
