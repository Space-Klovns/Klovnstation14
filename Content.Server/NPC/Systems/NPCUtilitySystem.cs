using Content.Server.Fluids.EntitySystems;
using Content.Server.Hands.Systems;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Queries.Considerations;
using Content.Server.NPC.Queries.Curves;
using Content.Server.NPC.Queries.Queries;
using Content.Server.Nutrition.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Fluids.Components;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Storage.Components;
using Content.Shared.Stunnable;
using Content.Shared.Tools.Systems;
using Content.Shared.Turrets;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Whitelist;
using Microsoft.Extensions.ObjectPool;
using Robust.Server.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Content.Shared.Atmos.Components;
using System.Linq;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Temperature.Components;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared._KS14.IoC; // KS14: ANK
using Content.Shared.Containers.ItemSlots; // KS14: ANK
using Content.Shared.Weapons.Ranged.Systems; // KS14: ANK

namespace Content.Server.NPC.Systems;

/// <summary>
/// Handles utility queries for NPCs.
/// </summary>
public sealed partial class NPCUtilitySystem : EntitySystem
{
    [Dependency] private ContainerSystem _container = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private HandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IngestionSystem _ingestion = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private NpcFactionSystem _npcFaction = default!;
    [Dependency] private PuddleSystem _puddle = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private WeldableSystem _weldable = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private MobThresholdSystem _thresholdSystem = default!;
    [Dependency] private TurretTargetSettingsSystem _turretTargetSettings = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedStealthSystem _stealth = default!;
    [Dependency] private EntityQuery<PuddleComponent> _puddleQuery = default!;
    [Dependency] private SystemCollectionHookManager _collectionHook = default!; // KS14: ANK
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!; // KS14: ANK
    [Dependency] private Content.Shared._KS14.Planet.KsPlanetWrapSystem _ksPlanetWrap = default!; // KS14
    private readonly List<System.Numerics.Vector2> _ksSearchCentres = new(); // KS14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded); // KS14: ANK
        _collectionHook.HookAction(InitializeConsiderations);
    }

    // KS14: ANK
    private void InitializeConsiderations(IDependencyCollection dependencyCollection)
    {
        foreach (var compound in ProtoMan.EnumeratePrototypes<UtilityQueryPrototype>())
        {
            foreach (var consideration in compound.Considerations)
                consideration.Initialise(dependencyCollection);

            foreach (var query in compound.Query)
                query.Initialise(dependencyCollection);
        }
    }

    // KS14: ANK
    private void OnPrototypesReloaded(PrototypesReloadedEventArgs obj) => InitializeConsiderations(_collectionHook.DependencyCollection);

    private ObjectPool<HashSet<EntityUid>> _entPool =
        new DefaultObjectPool<HashSet<EntityUid>>(new SetPolicy<EntityUid>(), 256);

    // Temporary caches.
    private List<EntityUid> _entityList = new();
    private HashSet<Entity<IComponent>> _entitySet = new();
    private List<EntityPrototype.ComponentRegistryEntry> _compTypes = new();

    /// <summary>
    /// Runs the UtilityQueryPrototype and returns the best-matching entities.
    /// </summary>
    /// <param name="bestOnly">Should we only return the entity with the best score.</param>
    public UtilityResult GetEntities(
        NPCBlackboard blackboard,
        string proto,
        bool bestOnly = true)
    {
        // TODO: PickHostilesop or whatever needs to juse be UtilityQueryOperator

        var weh = ProtoMan.Index<UtilityQueryPrototype>(proto);
        var ents = KsGather(blackboard, weh); // KS14: shared with KsGetHighest

        if (ents.Count == 0)
        {
            _entPool.Return(ents);
            return UtilityResult.Empty;
        }

        // KS14 start: a locking shooter stays on the target it has while that target is still valid and in sight
        if (bestOnly && KsTryKeepCurrentTarget(blackboard, weh, ents, out var keptTarget))
        {
            blackboard.Remove<EntityUid>(NPCBlackboard.UtilityTarget);
            _entPool.Return(ents);
            return keptTarget;
        }
        // KS14 end

        var results = new Dictionary<EntityUid, float>();
        var highestScore = 0f;

        foreach (var ent in ents)
        {
            if (results.Count > weh.Limit)
                break;

            var score = KsScore(blackboard, ent, weh, bestOnly, highestScore); // KS14: moved out, shared with KsGetHighest

            if (score <= 0f)
                continue;

            highestScore = MathF.Max(score, highestScore);
            results.Add(ent, score);
        }

        var result = new UtilityResult(results);
        blackboard.Remove<EntityUid>(NPCBlackboard.UtilityTarget);
        _entPool.Return(ents);
        return result;
    }

    // KS14 start: the gather and the scoring of GetEntities, moved out unchanged to share with KsGetHighest
    private HashSet<EntityUid> KsGather(NPCBlackboard blackboard, UtilityQueryPrototype weh)
    {
        var ents = _entPool.Get();

        foreach (var query in weh.Query)
        {
            switch (query)
            {
                case UtilityQueryFilter filter:
                    Filter(blackboard, ents, filter);
                    break;
                default:
                    Add(blackboard, ents, query);
                    break;
            }
        }

        return ents;
    }

    private float KsScore(NPCBlackboard blackboard, EntityUid ent, UtilityQueryPrototype weh, bool bestOnly, float highestScore)
    {
        var score = 1f;

        foreach (var con in weh.Considerations)
        {
            var conScore = GetScore(blackboard, ent, con);
            var curve = con.Curve;
            var curveScore = GetScore(curve, conScore);

            var adjusted = GetAdjustedScore(curveScore, weh.Considerations.Count);
            score *= adjusted;

            // If the score is too low OR we only care about best entity then early out.
            // Due to the adjusted score only being able to decrease it can never exceed the highest from here.
            if (score <= 0f || bestOnly && score <= highestScore)
            {
                break;
            }
        }

        return score;
    }
    // KS14 end

    internal /* KS14: private -> internal, reused by TacticalPositionOperator */ float GetScore(IUtilityCurve curve, float conScore)
    {
        // KS14: ANK: the entire point of HighScore and LowScore instead of concrete 1f and 0f is so that some bool curves can be lenient instead of being binary fails (a false would be able to heavily discourage some utility target, but not outright eliminate it)

        switch (curve)
        {
            case BoolCurve boolCurve /* KS14: ANK: Defined */:
                return conScore > 0f ? boolCurve.HighScore : boolCurve.LowScore; // KS14: ANK: Use LowScore and HighScore instead of 1f and 0f
            case InverseBoolCurve inverseBoolCurve /* KS14: ANK: Defined */:
                return conScore.Equals(0f) ? inverseBoolCurve.HighScore : inverseBoolCurve.LowScore; // KS14: ANK: Use LowScore and HighScore instead of 1f and 0f
            case PresetCurve presetCurve:
                return GetScore(ProtoMan.Index<UtilityCurvePresetPrototype>(presetCurve.Preset).Curve, conScore);
            case QuadraticCurve quadraticCurve:
                return Math.Clamp(quadraticCurve.Slope * MathF.Pow(conScore - quadraticCurve.XOffset, quadraticCurve.Exponent) + quadraticCurve.YOffset, 0f, 1f);
            default:
                throw new NotImplementedException();
        }
    }

    internal /* KS14: private -> internal, reused by KsLogicCon */ float GetScore(NPCBlackboard blackboard, EntityUid targetUid, UtilityConsideration consideration)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        switch (consideration)
        {
            case FoodValueCon:
                {
                    // do we have a mouth available? Is the food item opened?
                    if (!_ingestion.CanConsume(owner, targetUid))
                        return 0f;

                    var avoidBadFood = !HasComp<IgnoreBadFoodComponent>(owner);

                    // only eat when hungry or if it will eat anything
                    if (TryComp<HungerComponent>(owner, out var hunger) && hunger.CurrentThreshold > HungerThreshold.Okay && avoidBadFood)
                        return 0f;

                    // no mouse don't eat the uranium-235
                    if (avoidBadFood && HasComp<BadFoodComponent>(targetUid))
                        return 0f;

                    var nutrition = _ingestion.TotalNutrition(targetUid, owner);
                    if (nutrition == 0.0f)
                        return 0f;

                    return 1f;
                }
            case DrinkValueCon:
                {
                    // can't drink closed drinks and can't drink with a mask on...
                    if (!_ingestion.CanConsume(owner, targetUid))
                        return 0f;

                    // only drink when thirsty
                    if (TryComp<ThirstComponent>(owner, out var thirst) && thirst.CurrentThirstThreshold > ThirstThreshold.Okay)
                        return 0f;

                    // no janicow don't drink the blood puddle
                    if (HasComp<BadDrinkComponent>(targetUid))
                        return 0f;

                    // needs to have something that will satiate thirst, mice wont try to drink 100% pure mutagen.
                    // We don't check if the solution is metabolizable cause all drinks should be currently.
                    // If that changes then simply use the other overflow.
                    var hydration = _ingestion.TotalHydration(targetUid);
                    if (hydration <= 1.0f)
                        return 0f;

                    return 1f;
                }
            case OrderedTargetCon:
                {
                    if (!blackboard.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var orderedTarget, EntityManager))
                        return 0f;

                    if (targetUid != orderedTarget)
                        return 0f;

                    return 1f;
                }
            case TargetAccessibleCon:
                {
                    if (_container.TryGetContainingContainer(targetUid, out var container))
                    {
                        if (container.Owner == owner)
                            return 0f;

                        if (TryComp<EntityStorageComponent>(container.Owner, out var storageComponent))
                        {
                            if (storageComponent is { Open: false } && _weldable.IsWelded(container.Owner))
                            {
                                return 0.0f;
                            }
                        }
                        else
                        {
                            // If we're in a container (e.g. held or whatever) then we probably can't get it. Only exception
                            // Is a locker / crate
                            // TODO: Some mobs can break it so consider that.
                            return 0.0f;
                        }
                    }

                    // TODO: Pathfind there, though probably do it in a separate con.
                    return 1f;
                }
            case TargetAmmoMatchesCon:
                {
                    if (!blackboard.TryGetValue(NPCBlackboard.ActiveHand, out string? activeHand, EntityManager) ||
                        !_hands.TryGetHeldItem(owner, activeHand, out var heldEntity) ||
                        !TryComp<ItemSlotsComponent>(heldEntity.Value, out var heldSlotsComponent) || // KS14: a held melee weapon has no slots: resolving them would log an error
                        !_itemSlotsSystem.TryGetSlot(heldEntity.Value, SharedGunSystem.MagazineSlot, out var magazineSlot, heldSlotsComponent)) // KS14: ANK: use itemslot
                    {
                        return 0f;
                    }

                    if (_whitelistSystem.IsWhitelistFailOrNull(magazineSlot.Whitelist, targetUid)) // KS14: ANK: use itemslot
                    {
                        return 0f;
                    }

                    return 1f;
                }
            case TargetDistanceCon:
                {
                    var radius = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(EntityManager), EntityManager);

                    if (!TryComp(targetUid, out TransformComponent? targetXform) ||
                        !TryComp(owner, out TransformComponent? xform))
                    {
                        return 0f;
                    }

                    if (!_ksPlanetWrap.TryDistance(targetXform.Coordinates, xform.Coordinates, out var distance)) // KS14: targetXform.Coordinates.TryDistance(EntityManager, _transform, xform.Coordinates, out var distance)
                    {
                        return 0f;
                    }

                    return Math.Clamp(distance / radius, 0f, 1f);
                }
            case TargetIsVisibleCon:
                {
                    if (!TryComp(targetUid, out StealthComponent? stealth))
                        return 1f; // If there is no StealthComponent, we see it.

                    // Checking the visibility level
                    var visibility = _stealth.GetVisibility(targetUid, stealth);
                    return visibility >= 0.5f ? 1f : 0f; // Visibility threshold 0.5
                }
            case TargetAmmoCon:
                {
                    if (!HasComp<GunComponent>(targetUid))
                        return 0f;

                    var ev = new GetAmmoCountEvent();
                    RaiseLocalEvent(targetUid, ref ev);

                    if (ev.Count == 0)
                        return 0f;

                    // Wat
                    if (ev.Capacity == 0)
                        return 1f;

                    return (float)ev.Count / ev.Capacity;
                }
            case TargetHealthCon con:
                {
                    if (!TryComp(targetUid, out DamageableComponent? damage) || !TryComp(targetUid, out MobThresholdsComponent? threshold))
                        return 0f;

                    var totalDamage = _damageable.GetTotalDamage((targetUid, damage));
                    if (con.TargetState != MobState.Invalid && _thresholdSystem.TryGetPercentageForState(targetUid, con.TargetState, totalDamage, out var percentage, threshold))
                        return Math.Clamp((float)(1 - percentage), 0f, 1f);
                    if (_thresholdSystem.TryGetIncapPercentage(targetUid, totalDamage, out var incapPercentage, threshold))
                        return Math.Clamp((float)(1 - incapPercentage), 0f, 1f);
                    return 0f;
                }
            case TargetInLOSCon:
                {
                    var radius = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(EntityManager), EntityManager);

                    return _examine.InRangeUnOccluded(owner, targetUid, radius + 0.5f, null) ? 1f : 0f;
                }
            case TargetInLOSOrCurrentCon:
                {
                    var radius = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(EntityManager), EntityManager);
                    const float bufferRange = 0.5f;

                    if (blackboard.TryGetValue<EntityUid>("Target", out var currentTarget, EntityManager) &&
                        currentTarget == targetUid &&
                        TryComp(owner, out TransformComponent? xform) &&
                        TryComp(targetUid, out TransformComponent? targetXform) &&
                        _ksPlanetWrap.TryDistance(xform.Coordinates, targetXform.Coordinates, out var distance) /* KS14: the short way round a wrapping planet */ &&
                        distance <= radius + bufferRange)
                    {
                        return 1f;
                    }

                    return _examine.InRangeUnOccluded(owner, targetUid, radius + bufferRange, null) ? 1f : 0f;
                }
            case TargetIsAliveCon:
                {
                    return _mobState.IsAlive(targetUid) ? 1f : 0f;
                }
            case TargetIsCritCon:
                {
                    return _mobState.IsCritical(targetUid) ? 1f : 0f;
                }
            case TargetIsDeadCon:
                {
                    return _mobState.IsDead(targetUid) ? 1f : 0f;
                }
            case TargetMeleeCon:
                {
                    if (TryComp<MeleeWeaponComponent>(targetUid, out var melee))
                    {
                        // KS14 start: lets the NPC replace the score
                        var ksScoreEvent = new Content.Server._KS14.NPC.Melee.KsGetMeleePickupScoreEvent((targetUid, melee));
                        RaiseLocalEvent(owner, ref ksScoreEvent);
                        if (ksScoreEvent.Score is { } ksScore)
                            return ksScore;
                        // KS14 end
                        return melee.Damage.GetTotal().Float() * melee.AttackRate / 100f;
                    }

                    return 0f;
                }
            case TargetOnFireCon:
                {
                    if (TryComp(targetUid, out FlammableComponent? fire) && fire.OnFire)
                        return 1f;
                    return 0f;
                }
            case TargetIsStunnedCon:
                {
                    return HasComp<StunnedComponent>(targetUid) ? 1f : 0f;
                }
            case TurretTargetingCon:
                {
                    if (!TryComp<TurretTargetSettingsComponent>(owner, out var turretTargetSettings) ||
                        _turretTargetSettings.EntityIsTargetForTurret((owner, turretTargetSettings), targetUid))
                        return 1f;

                    return 0f;
                }
            case TargetLowTempCon con:
                {
                    if (!TryComp<TemperatureComponent>(targetUid, out var temperature))
                        return 0f;

                    return temperature.CurrentTemperature <= con.MinTemp ? 1f : 0f;
                }
            default:
                return consideration.GetScore(blackboard, owner, targetUid); // KS14: ANK - Custom considerations should override this method to provide their score
        }
    }

    internal /* KS14: private -> internal, reused by TacticalPositionOperator */ float GetAdjustedScore(float score, int considerations)
    {
        /*
        * Now using the geometric mean
        * for n scores you take the n-th root of the scores multiplied
        * e.g. a, b, c scores you take Math.Pow(a * b * c, 1/3)
        * To get the ACTUAL geometric mean at any one stage you'd need to divide by the running consideration count
        * however, the downside to this is it will fluctuate up and down over time.
        * For our purposes if we go below the minimum threshold we want to cut it off, thus we take a
        * "running geometric mean" which can only ever go down (and by the final value will equal the actual geometric mean).
        */

        // KS14 start: the power of 0 or 1 is itself, and most curves answer yes or no
        if (score is 0f or 1f)
            return score;
        // KS14 end

        var adjusted = MathF.Pow(score, 1 / (float)considerations);
        return Math.Clamp(adjusted, 0f, 1f);
    }

    private void Add(NPCBlackboard blackboard, HashSet<EntityUid> entities, UtilityQuery query)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var vision = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(EntityManager), EntityManager);

        switch (query)
        {
            case ComponentQuery compQuery:
                {
                    if (compQuery.Components.Count == 0)
                        return;

                    var mapPos = _transform.GetMapCoordinates(owner, xform: Transform(owner));
                    _compTypes.Clear();
                    var i = -1;
                    EntityPrototype.ComponentRegistryEntry compZero = default!;

                    foreach (var compType in compQuery.Components.Values)
                    {
                        i++;

                        if (i == 0)
                        {
                            compZero = compType;
                            continue;
                        }

                        _compTypes.Add(compType);
                    }

                    _entitySet.Clear();
                    // KS14 Start: on a wrapping planet, also what stands just across the seam
                    // _lookup.GetEntitiesInRange(compZero.Component.GetType(), mapPos, vision, _entitySet);
                    _ksPlanetWrap.SearchCentres(mapPos.MapId, mapPos.Position, vision, _ksSearchCentres);

                    foreach (var ksCentre in _ksSearchCentres)
                    {
                        _lookup.GetEntitiesInRange(compZero.Component.GetType(), new Robust.Shared.Map.MapCoordinates(ksCentre, mapPos.MapId), vision, _entitySet);
                    }
                    // KS14 End

                    foreach (var comp in _entitySet)
                    {
                        var ent = comp.Owner;

                        if (ent == owner)
                            continue;

                        var othersFound = true;

                        foreach (var compOther in _compTypes)
                        {
                            if (!HasComp(ent, compOther.Component.GetType()))
                            {
                                othersFound = false;
                                break;
                            }
                        }

                        if (!othersFound)
                            continue;

                        entities.Add(ent);
                    }

                    break;
                }
            case InventoryQuery:
                {
                    if (!_inventory.TryGetContainerSlotEnumerator(owner, out var enumerator))
                        break;

                    while (enumerator.MoveNext(out var slot))
                    {
                        foreach (var child in slot.ContainedEntities)
                        {
                            RecursiveAdd(child, entities);
                        }
                    }

                    break;
                }
            case NearbyHostilesQuery:
                {
                    _npcFaction.KsAddNearbyHostiles(owner, vision, entities); // KS14: without the enumerator chain
                    break;
                }
            default:
                query.AddEntities(blackboard, owner, entities); // KS14: custom queries add their own; throw new NotImplementedException() moved into the base
                break;
        }
    }

    private void RecursiveAdd(EntityUid uid, HashSet<EntityUid> entities)
    {
        // TODO: Probably need a recursive struct enumerator on engine.
        var xform = Transform(uid);
        var enumerator = xform.ChildEnumerator;
        entities.Add(uid);

        while (enumerator.MoveNext(out var child))
        {
            RecursiveAdd(child, entities);
        }
    }

    private void Filter(NPCBlackboard blackboard, HashSet<EntityUid> entities, UtilityQueryFilter filter)
    {
        switch (filter)
        {
            case Content.Server.NPC.Queries.Queries.ComponentFilter compFilter:
                {
                    _entityList.Clear();

                    foreach (var ent in entities)
                    {
                        foreach (var comp in compFilter.Components)
                        {
                            var hasComp = HasComp(ent, comp.Value.Component.GetType());
                            if (!compFilter.RetainWithComp == hasComp)
                            {
                                _entityList.Add(ent);
                                break;
                            }
                        }
                    }

                    foreach (var ent in _entityList)
                    {
                        entities.Remove(ent);
                    }

                    break;
                }
            case RemoveAnchoredFilter:
                {
                    _entityList.Clear();

                    foreach (var ent in entities)
                    {
                        if (!TryComp(ent, out TransformComponent? xform))
                            continue;

                        if (xform.Anchored)
                            _entityList.Add(ent);
                    }

                    foreach (var ent in _entityList)
                    {
                        entities.Remove(ent);
                    }

                    break;
                }
            case PuddleFilter:
                {
                    _entityList.Clear();

                    foreach (var ent in entities)
                    {
                        if (!_puddleQuery.TryGetComponent(ent, out var puddleComp) ||
                            !_solutions.TryGetSolution(ent, puddleComp.SolutionName, out _, out var sol) ||
                            _puddle.CanFullyEvaporate(sol))
                        {
                            _entityList.Add(ent);
                        }
                    }

                    foreach (var ent in _entityList)
                    {
                        entities.Remove(ent);
                    }

                    break;
                }
            default:
                throw new NotImplementedException();
        }
    }
}

public readonly record struct UtilityResult(Dictionary<EntityUid, float> Entities)
{
    public static readonly UtilityResult Empty = new(new Dictionary<EntityUid, float>());

    public readonly Dictionary<EntityUid, float> Entities = Entities;

    /// <summary>
    /// Returns the entity with the highest score.
    /// </summary>
    public EntityUid GetHighest()
    {
        if (Entities.Count == 0)
            return EntityUid.Invalid;

        return Entities.MaxBy(x => x.Value).Key;
    }

    /// <summary>
    /// Returns the entity with the lowest score. This does not consider entities with a 0 (invalid) score.
    /// </summary>
    public EntityUid GetLowest()
    {
        if (Entities.Count == 0)
            return EntityUid.Invalid;

        return Entities.MinBy(x => x.Value).Key;
    }

    /// <summary>
    /// Returns a GetEnumerable sorted in descending score.
    /// </summary>
    public IEnumerable<KeyValuePair<EntityUid, float>> GetEnumerable()
    {
        return Entities.OrderByDescending(x => x.Value);
    }
}
