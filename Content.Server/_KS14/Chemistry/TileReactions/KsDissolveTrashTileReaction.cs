using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Chemistry.TileReactions;

/// <summary>
///     Dissolves the loose trash lying on a tile: every unanchored, uncontained, lifeless and empty entity
///         tagged as trash (spent casings, wrappers), for <see cref="DissolveCost"/> of the reagent each, until the reagent runs out.
/// </summary>
[DataDefinition]
public sealed partial class KsDissolveTrashTileReaction : ITileReaction
{
    private static readonly ProtoId<TagPrototype> TrashTag = "Trash";

    /// <summary>
    ///     How much of the reagent dissolving one item costs.
    /// </summary>
    [DataField]
    public FixedPoint2 DissolveCost = FixedPoint2.New(1);

    [DataField]
    public SoundSpecifier DissolveSound = new SoundPathSpecifier("/Audio/Effects/Chemistry/bubbles.ogg");

    public FixedPoint2 TileReact(TileRef tile,
        ReagentPrototype reagent,
        FixedPoint2 reactVolume,
        IEntityManager entityManager,
        List<ReagentData>? data)
    {
        if (reactVolume < DissolveCost)
            return FixedPoint2.Zero;

        var lookupSystem = entityManager.System<EntityLookupSystem>();
        var audioSystem = entityManager.System<SharedAudioSystem>();

        var used = FixedPoint2.Zero;
        var dissolvedAny = false;
        foreach (var uid in lookupSystem.GetLocalEntitiesIntersecting(tile, 0f, LookupFlags.Uncontained))
        {
            if (used + DissolveCost > reactVolume)
                break;

            // Dissolved already this tick, by another splash.
            if (entityManager.IsQueuedForDeletion(uid) || !IsLooseTrash(uid, entityManager))
                continue;

            entityManager.QueueDeleteEntity(uid);
            dissolvedAny = true;
            used += DissolveCost;
        }

        if (dissolvedAny)
            audioSystem.PlayPvs(DissolveSound, entityManager.System<SharedMapSystem>().ToCenterCoordinates(tile));

        return used;
    }

    /// <summary>
    ///     Whether the entity is litter lying on the floor: trash that is unanchored, not in a container, not alive,
    ///         and holds nothing (no contained entities, no reagents).
    /// </summary>
    private static bool IsLooseTrash(EntityUid uid, IEntityManager entityManager)
    {
        if (!entityManager.System<TagSystem>().HasTag(uid, TrashTag) ||
            entityManager.System<SharedContainerSystem>().IsEntityInContainer(uid) ||
            entityManager.GetComponent<TransformComponent>(uid).Anchored ||
            entityManager.HasComponent<MobStateComponent>(uid))
            return false;

        if (entityManager.TryGetComponent<ContainerManagerComponent>(uid, out var containerManager))
        {
            foreach (var container in containerManager.Containers.Values)
            {
                foreach (var contained in container.ContainedEntities)
                {
                    // Solution entities live in a container of their own, whether they hold anything is checked below.
                    if (!entityManager.HasComponent<SolutionComponent>(contained))
                        return false;
                }
            }
        }

        foreach (var (_, solution) in entityManager.System<SharedSolutionContainerSystem>().EnumerateSolutions((uid, null)))
        {
            if (solution.Comp.Solution.Volume > FixedPoint2.Zero)
                return false;
        }

        return true;
    }
}
