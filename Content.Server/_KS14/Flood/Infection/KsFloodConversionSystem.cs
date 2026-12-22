using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Server.Speech.Components;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Turns hosts into new forms and revives fallen combat forms, at the cost of one infector.
/// </summary>
public sealed partial class KsFloodConversionSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private KsFloodBodySystem _bodySystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private EntityQuery<HumanoidProfileComponent> _humanoidQuery = default!;
    [Dependency] private EntityQuery<KsFloodBasicFormComponent> _basicFormQuery = default!;
    [Dependency] private EntityQuery<KsFloodHostComponent> _hostQuery = default!;
    [Dependency] private EntityQuery<MonkeyAccentComponent> _monkeyQuery = default!;

    private readonly HashSet<Entity<KsFloodFormComponent>> _nearbyForms = new();

    /// <summary>
    /// Whether the hive has room for what a host would turn into. There is always room for a player.
    /// </summary>
    public bool CanConvert(EntityUid hostUid)
        => _mindSystem.TryGetMind(hostUid, out _, out _) || _hiveSystem.CanSpawn(infectors: false);

    /// <summary>
    /// Replaces a host with the form its body makes, and uses up one infector.
    /// </summary>
    public void Convert(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        var formUid = _bodySystem.Replace(hostUid, GetConvertedForm(entity, hostUid), next =>
        {
            _bodySystem.CarryName(hostUid, next);

            // Only newly infected hosts with a mind get the source's health bonus.
            if (_mindSystem.TryGetMind(hostUid, out _, out _))
                _bodySystem.GiveHostBonus(next);
        });
        _hiveSystem.AddInfectedHost();
        SpendInfector(entity, formUid);
    }

    /// <summary>
    /// Revives a fallen combat form in range that has not been revived before, and uses up one infector.
    /// </summary>
    public bool TryReanimate(Entity<KsFloodInfectorComponent> entity)
    {
        _nearbyForms.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.ReanimateRange, _nearbyForms);
        foreach (var corpse in _nearbyForms)
        {
            if (!CanReanimate(entity, corpse))
                continue;

            var formUid = _bodySystem.Replace(corpse, GetReanimatedForm(entity, corpse), next =>
            {
                _formSystem.SetReanimated(next, true);
                _bodySystem.CarryName(corpse, next);
            });
            SpendInfector(entity, formUid);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Takes one member from the swarm. The last one deletes the infector, and its player moves into the new form
    /// unless that body already has one.
    /// </summary>
    private void SpendInfector(Entity<KsFloodInfectorComponent> entity, EntityUid formUid)
    {
        if (_swarmSystem.TrySpendMember(entity.Owner))
            return;

        if (!_mindSystem.TryGetMind(formUid, out _, out _) &&
            _mindSystem.TryGetMind(entity, out var mindUid, out var mindComponent))
            _mindSystem.TransferTo(mindUid, formUid, mind: mindComponent);

        QueueDel(entity);
    }

    private bool CanReanimate(Entity<KsFloodInfectorComponent> entity, Entity<KsFloodFormComponent> corpse)
    {
        return corpse.Comp is { Form: KsFloodFormKind.Combat, Reanimated: false } && _mobStateSystem.IsDead(corpse) &&
               !EntityManager.IsQueuedForDeletion(corpse) && !_hostQuery.HasComp(corpse) &&
               !_containerSystem.IsEntityOrParentInContainer(corpse) &&
               _interactionSystem.InRangeUnobstructed(entity.Owner, corpse.Owner, entity.Comp.ReanimateRange) &&
               (!_formSystem.IsAutonomous(corpse) || _hiveSystem.CanSpawn(infectors: false));
    }

    private EntProtoId GetConvertedForm(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        var isHumanoid = _humanoidQuery.TryComp(hostUid, out var humanoidComponent);
        if (isHumanoid && entity.Comp.SpeciesForms.TryGetValue(humanoidComponent!.Species, out var speciesForm))
            return speciesForm;

        if (_monkeyQuery.HasComp(hostUid))
            return entity.Comp.MonkeyForm;

        return isHumanoid ? entity.Comp.HumanoidForm : entity.Comp.AnimalForm;
    }

    private EntProtoId GetReanimatedForm(Entity<KsFloodInfectorComponent> entity, EntityUid corpseUid)
    {
        return _basicFormQuery.HasComp(corpseUid) && Prototype(corpseUid) is { } prototype
            ? prototype.ID
            : entity.Comp.HumanoidForm;
    }
}
