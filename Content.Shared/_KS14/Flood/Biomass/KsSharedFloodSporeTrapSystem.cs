using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.StepTrigger.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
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
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedJitteringSystem _jitteringSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;

    /// <summary>
    /// Whether a new trap would be on top of another, or have as many traps around it as it tolerates.
    /// </summary>
    /// <remarks>
    /// Goes through the traps rather than a physics query, so that predicted and authoritative traps count alike.
    /// </remarks>
    /// <param name="grid">The grid to look on.</param>
    /// <param name="coordinates">Where the new trap would lie, relative to the grid.</param>
    /// <param name="newTrapComponent">The new trap's data, from its prototype.</param>
    public bool IsCrowded(
        Entity<MapGridComponent> grid,
        EntityCoordinates coordinates,
        KsFloodSporeTrapComponent newTrapComponent,
        out bool onlyTooClose)
    {
        onlyTooClose = false;
        var count = 0;
        var query = AllEntityQuery<KsFloodSporeTrapComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.ParentUid != grid.Owner || EntityManager.IsQueuedForDeletion(uid))
                continue;

            var distance = (transformComponent.LocalPosition - coordinates.Position).Length();
            if (distance <= newTrapComponent.CrowdRadius && ++count >= newTrapComponent.CrowdLimit)
            {
                onlyTooClose = false;
                return true;
            }

            onlyTooClose |= distance < newTrapComponent.MinSpacing;
        }

        return onlyTooClose;
    }

    /// <summary>
    /// Whether a trap lies on a tile.
    /// </summary>
    public bool HasTrapOnTile(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var query = AllEntityQuery<KsFloodSporeTrapComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.ParentUid == grid.Owner && !EntityManager.IsQueuedForDeletion(uid) &&
                _mapSystem.TileIndicesFor(grid, grid.Comp, transformComponent.Coordinates) == tile)
                return true;
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnStepTriggerAttempt(Entity<KsFloodSporeTrapComponent> entity, ref StepTriggerAttemptEvent args)
    {
        // Only mobs have a state to be alive in.
        args.Continue |= !_formQuery.HasComp(args.Tripper) && _mobStateSystem.IsAlive(args.Tripper);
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
        _audioSystem.PlayPredicted(entity.Comp.SwellSound, entity, args.Tripper);
    }
}
