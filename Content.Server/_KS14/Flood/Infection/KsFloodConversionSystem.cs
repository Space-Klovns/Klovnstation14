using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Humanoid;
using Content.Shared.Mind;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood.Infection;

/// <summary>
/// Turns hosts into new forms and revives fallen combat forms, at the cost of one infector.
/// </summary>
public sealed partial class KsFloodConversionSystem : EntitySystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodInfectionEffectsSystem _effectsSystem = default!;
    [Dependency] private KsFloodHiveSystem _hiveSystem = default!;
    [Dependency] private KsFloodSwarmSystem _swarmSystem = default!;
    [Dependency] private KsFloodBodySystem _bodySystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private EntityQuery<HumanoidProfileComponent> _humanoidQuery = default!;
    [Dependency] private EntityQuery<KsFloodHostFormComponent> _hostFormQuery = default!;

    private readonly List<Entity<KsFloodFormComponent>> _fallenForms = new();

    /// <summary>
    /// Whether the hive has room for what a host would turn into. There is always room for a player.
    /// </summary>
    public bool CanConvert(EntityUid hostUid)
        => IsExemptFromCap(hostUid) || _hiveSystem.CanSpawn(infectors: false);

    /// <summary>
    /// Whether a host may be converted even when the hive is full, as it has a player's mind.
    /// </summary>
    public bool IsExemptFromCap(EntityUid hostUid)
        => _mindSystem.TryGetMind(hostUid, out _, out _);

    /// <summary>
    /// Replaces a host with the form its body makes, and uses up one infector.
    /// </summary>
    public void Convert(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        var (form, look) = GetConvertedForm(entity, hostUid);
        var formUid = _bodySystem.Replace(hostUid, form, next =>
        {
            if (look != null)
                _formSystem.SetLook(next.Owner, look);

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
        _formSystem.GetFallenFormsInReach(entity, entity.Comp.ReanimateRange, _fallenForms);
        foreach (var corpse in _fallenForms)
        {
            if (corpse.Comp.RevivesAs is not { } revivedForm || !CanReanimate(corpse))
                continue;

            var formUid = _bodySystem.Replace(corpse, revivedForm, next =>
            {
                _formSystem.SetReanimated(next, true);
                _formSystem.CopyLook(corpse, next);
                _bodySystem.CarryName(corpse, next);
            });
            _effectsSystem.PlayReanimated(entity, formUid);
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

    private bool CanReanimate(Entity<KsFloodFormComponent> corpse)
        => !_formSystem.IsAutonomous(corpse) || _hiveSystem.CanSpawn(infectors: false);

    private (EntProtoId Form, KsFloodLook? Look) GetConvertedForm(Entity<KsFloodInfectorComponent> entity, EntityUid hostUid)
    {
        if (_hostFormQuery.TryComp(hostUid, out var hostFormComponent))
            return (hostFormComponent.Form, hostFormComponent.Look);

        if (!_humanoidQuery.TryComp(hostUid, out var humanoidComponent))
            return (entity.Comp.AnimalForm, null);

        return (entity.Comp.HumanoidForm, entity.Comp.SpeciesLooks.GetValueOrDefault(humanoidComponent.Species));
    }
}
