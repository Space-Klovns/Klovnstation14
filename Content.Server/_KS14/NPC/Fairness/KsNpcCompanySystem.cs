using Content.Server._KS14.NPC.Utility;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Fairness;

/// <summary>
///     Who is near whom among NPCs with <see cref="KsNpcFairnessComponent"/>. Whether one has a living friendly one near it
///         (within <see cref="KsNpcSoloSettings.CompanyRange"/> and <see cref="KsNpcSurviveSettings.AloneRange"/>) is
///         worked out at most once per <see cref="KsNpcFairnessComponent.CompanyInterval"/>, when first asked, and kept on the
///         component (<see cref="KsNpcFairnessComponent.HasCompanySolo"/>, <see cref="KsNpcFairnessComponent.HasCompanyAlone"/>):
///         one footsoldier plan asks it from many preconditions, and each reads the same answer. One arriving, leaving or
///         going down makes every answer due again at once; one walking up or away is seen within the interval.
///     Also finds the friendly witnesses of one going down (<see cref="GetFriendlyWitnesses"/>), for every behaviour that
///         answers a comrade's fall.
/// </summary>
public sealed partial class KsNpcCompanySystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private KsNpcFireTurnSystem _ksNpcFireTurnSystem = default!;

    [Dependency] private EntityQuery<KsNpcFairnessComponent> _fairnessQuery = default!;
    [Dependency] private EntityQuery<NpcFactionMemberComponent> _factionMemberQuery = default!;

    private readonly HashSet<Entity<KsNpcFairnessComponent>> _nearbyAllies = new();

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsNpcFairnessComponent> entity, ref MapInitEvent args)
    {
        MakeCompanyDue();
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsNpcFairnessComponent> entity, ref ComponentShutdown args)
    {
        MakeCompanyDue();
        _ksNpcFireTurnSystem.ReleaseTurn(entity.Owner); // only one system may have this pair
    }

    [SubscribeLocalEvent]
    private void OnKsNpcFairnessDowned(ref KsNpcFairnessDownedEvent args)
    {
        MakeCompanyDue();
    }

    /// <summary>
    ///     Whether a living friendly NPC with <see cref="KsNpcFairnessComponent"/> is within
    ///         <see cref="KsNpcSoloSettings.CompanyRange"/> of <paramref name="uid"/>. False without solo settings. Pure: a read,
    ///         worked out again only once the last answer is older than <see cref="KsNpcFairnessComponent.CompanyInterval"/>.
    /// </summary>
    public bool HasCompanySolo(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Solo != null &&
               EnsureCompany((uid, fairnessComponent)).HasCompanySolo;
    }

    /// <summary>
    ///     Whether a living friendly NPC with <see cref="KsNpcFairnessComponent"/> is within
    ///         <see cref="KsNpcSurviveSettings.AloneRange"/> of <paramref name="uid"/>. False without the range. Pure: a read,
    ///         worked out again only once the last answer is older than <see cref="KsNpcFairnessComponent.CompanyInterval"/>.
    /// </summary>
    public bool HasCompanyAlone(EntityUid uid)
    {
        return _fairnessQuery.TryComp(uid, out var fairnessComponent) &&
               fairnessComponent.Survive?.AloneRange != null &&
               EnsureCompany((uid, fairnessComponent)).HasCompanyAlone;
    }

    /// <summary>
    ///     Fills <paramref name="witnesses"/> with every living NPC with <see cref="KsNpcFairnessComponent"/> on the map of
    ///         <paramref name="downedUid"/>, other than it, friendly to it and within the range <paramref name="rangeOf"/> gives
    ///         for its component (null: not a witness, for one without the settings). Deaths are rare, so this walks every
    ///         fairness NPC once.
    /// </summary>
    public void GetFriendlyWitnesses(EntityUid downedUid,
        Func<KsNpcFairnessComponent, float?> rangeOf,
        List<Entity<KsNpcFairnessComponent, TransformComponent>> witnesses)
    {
        witnesses.Clear();
        var downedMapCoordinates = _transformSystem.GetMapCoordinates(downedUid);
        var downedEntity = (downedUid, _factionMemberQuery.CompOrNull(downedUid));

        var query = EntityQueryEnumerator<KsNpcFairnessComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var fairnessComponent, out var transformComponent))
        {
            if (uid == downedUid ||
                rangeOf(fairnessComponent) is not { } range ||
                transformComponent.MapID != downedMapCoordinates.MapId)
            {
                continue;
            }

            var mapCoordinates = _transformSystem.GetMapCoordinates((uid, transformComponent));
            if ((mapCoordinates.Position - downedMapCoordinates.Position).Length() > range ||
                !_mobStateSystem.IsAlive(uid) ||
                !_npcFactionSystem.IsEntityFriendly((uid, _factionMemberQuery.CompOrNull(uid)), downedEntity))
            {
                continue;
            }

            witnesses.Add((uid, fairnessComponent, transformComponent));
        }
    }

    /// <summary>
    ///     Brings <paramref name="entity"/>'s company flags up to date if they are due, and returns its component.
    /// </summary>
    private KsNpcFairnessComponent EnsureCompany(Entity<KsNpcFairnessComponent> entity)
    {
        var fairnessComponent = entity.Comp;
        if (!NpcThrottle.TryConsume(ref fairnessComponent.NextCompanyCheck, _gameTiming.CurTime, fairnessComponent.CompanyInterval))
            return fairnessComponent;

        fairnessComponent.HasCompanySolo = fairnessComponent.Solo is { } soloSettings &&
                                           HasCompanyNear(entity.Owner, soloSettings.CompanyRange);
        fairnessComponent.HasCompanyAlone = fairnessComponent.Survive?.AloneRange is { } aloneRange &&
                                            HasCompanyNear(entity.Owner, aloneRange);
        return fairnessComponent;
    }

    /// <summary>
    ///     Makes every fairness NPC's company flags due: one arrived, left or went down. Rare, so this walks them all.
    /// </summary>
    private void MakeCompanyDue()
    {
        var query = EntityQueryEnumerator<KsNpcFairnessComponent>();
        while (query.MoveNext(out var fairnessComponent))
        {
            fairnessComponent.NextCompanyCheck = TimeSpan.Zero;
        }
    }

    /// <summary>
    ///     Whether a living friendly NPC with <see cref="KsNpcFairnessComponent"/> other than <paramref name="uid"/> is within
    ///         <paramref name="range"/> of it.
    /// </summary>
    private bool HasCompanyNear(EntityUid uid, float range)
    {
        _nearbyAllies.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(uid).Coordinates, range, _nearbyAllies);

        var ownerEntity = (uid, _factionMemberQuery.CompOrNull(uid));
        var found = false;
        foreach (var other in _nearbyAllies)
        {
            if (other.Owner != uid &&
                _mobStateSystem.IsAlive(other.Owner) &&
                _npcFactionSystem.IsEntityFriendly(ownerEntity, (other.Owner, _factionMemberQuery.CompOrNull(other.Owner))))
            {
                found = true;
                break;
            }
        }

        _nearbyAllies.Clear();
        return found;
    }
}
