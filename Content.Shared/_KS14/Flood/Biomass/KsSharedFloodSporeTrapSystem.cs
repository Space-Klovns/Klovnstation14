using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Humanoid;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Decides who sets off spore traps, makes them swell, and decides how close together they may grow.
/// </summary>
public abstract partial class KsSharedFloodSporeTrapSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<HumanoidProfileComponent> _humanoidQuery = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;
    [Dependency] private EntityQuery<KsFloodSporeTrapComponent> _sporeTrapQuery = default!;

    /// <summary>
    /// Whether there are already as many traps around a tile as a new one tolerates.
    /// </summary>
    /// <remarks>
    /// Goes by grid anchors rather than a physics query, so that predicted and authoritative traps count alike.
    /// </remarks>
    /// <param name="grid">The grid to look on.</param>
    /// <param name="center">The tile the new trap would be on.</param>
    /// <param name="newTrapComponent">The new trap's data, from its prototype.</param>
    public bool IsCrowded(Entity<MapGridComponent> grid, Vector2i center, KsFloodSporeTrapComponent newTrapComponent)
    {
        var radius = newTrapComponent.CrowdRadius;
        var count = 0;
        for (var x = -radius; x <= radius; x++)
        for (var y = -radius; y <= radius; y++)
        {
            foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(grid, grid.Comp, center + new Vector2i(x, y)))
            {
                if (_sporeTrapQuery.HasComp(anchoredUid) && !EntityManager.IsQueuedForDeletion(anchoredUid) &&
                    ++count >= newTrapComponent.CrowdLimit)
                    return true;
            }
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnStepTriggerAttempt(Entity<KsFloodSporeTrapComponent> entity, ref StepTriggerAttemptEvent args)
    {
        args.Continue |= _humanoidQuery.HasComp(args.Tripper) && !_formQuery.HasComp(args.Tripper) &&
                         _mobStateSystem.IsAlive(args.Tripper);
    }

    [SubscribeLocalEvent]
    private void OnStepTriggered(Entity<KsFloodSporeTrapComponent> entity, ref StepTriggeredOnEvent args)
    {
        if (entity.Comp.BurstAt != null)
            return;

        entity.Comp.BurstAt = GameTiming.CurTime + entity.Comp.SwellTime;
        Dirty(entity);
        _jitteringSystem.AddJitter(entity, entity.Comp.SwellJitterAmplitude, entity.Comp.SwellJitterFrequency);
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-flood-spores-swelling"), entity);
    }
}
