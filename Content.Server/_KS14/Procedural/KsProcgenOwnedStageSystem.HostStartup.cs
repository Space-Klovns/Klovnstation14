using System.Linq;
using System.Threading;
using Content.Server.Construction.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Construction.Components;
using Content.Shared.Containers;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Stacks;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageSystem
{
    [Dependency] private SharedContainerSystem _hostContainers = default!;

    private sealed record HostStartupFill(HashSet<EntityUid> Original, Dictionary<(string Prototype, int? StackCount), int> Expected);
    private sealed record HostedFillRecipe(string Container, string Prototype, int Count = 1,
        int? StackCount = null, string? OnlyWhenEmpty = null);

    private IEnumerable<string> HostedStartupPrototypes(string id)
    {
        if (!ProtoMan.TryIndex<EntityPrototype>(id, out var prototype))
            yield break;
        prototype.TryComp<ContainerFillComponent>(out var fill, Factory);
        prototype.TryComp<ComputerComponent>(out var computer, Factory);
        prototype.TryComp<PoweredLightComponent>(out var light, Factory);
        prototype.TryComp<MachineComponent>(out var machine, Factory);
        foreach (var recipe in DescribeHostedStartupFills(fill, computer, light, machine))
        {
            yield return recipe.Prototype;
            if (!TryHostedChildSolutions(recipe.Prototype, out var manager))
                continue;
            foreach (var solution in manager?.SolutionEnts ?? [])
                yield return solution.Id;
        }
    }

    private IEnumerable<HostedFillRecipe> DescribeHostedStartupFills(ContainerFillComponent? fill,
        ComputerComponent? computer, PoweredLightComponent? light, MachineComponent? machine)
    {
        if (fill != null)
        {
            foreach (var (container, entries) in fill.Containers)
            foreach (var entry in entries)
                yield return new(container, entry.Id);
        }
        if (computer?.BoardPrototype is { } computerBoard)
            yield return new("board", computerBoard.Id, OnlyWhenEmpty: "board");
        if (light?.HasLampOnSpawn is { } bulb)
            yield return new(SharedPoweredLightSystem.LightBulbContainer, bulb.Id);
        if (machine?.Board is not { } machineBoard)
            yield break;

        const string boardSlot = MachineFrameComponent.BoardContainerName;
        const string partsSlot = MachineFrameComponent.PartContainerName;
        yield return new(boardSlot, machineBoard.Id, OnlyWhenEmpty: boardSlot);
        if (!ProtoMan.TryIndex<EntityPrototype>(machineBoard.Id, out var board) || !board.TryComp<MachineBoardComponent>(out var parts, Factory))
        {
            yield return new(partsSlot, string.Empty, OnlyWhenEmpty: boardSlot);
            yield break;
        }

        foreach (var (stackId, amount) in parts.StackRequirements)
        {
            var spawn = ProtoMan.TryIndex(stackId, out var stack) ? stack.Spawn.Id : string.Empty;
            yield return new(partsSlot, spawn, StackCount: amount, OnlyWhenEmpty: boardSlot);
        }
        foreach (var part in parts.ComponentRequirements.Values.Concat(parts.TagRequirements.Values))
            yield return new(partsSlot, part.DefaultPrototype.Id, part.Amount, OnlyWhenEmpty: boardSlot);
    }

    private bool TryCaptureHostedStartupFills(IReadOnlyList<EntityUid> members, KsProcgenPrototypeManifest definitions,
        out Dictionary<(EntityUid Owner, string Container), HostStartupFill> fills, out int total,
        int allocationLimit, CancellationToken cancellationToken)
    {
        fills = new();
        total = 0;
        var available = allocationLimit - members.Count;
        var prototypes = definitions.Bodies.Where(body => body.Kind == KsProcgenPrototypeBodyKind.Entity)
            .Select(body => body.PrototypeId).ToHashSet(StringComparer.Ordinal);
        foreach (var uid in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (MetaData(uid).EntityLifeStage != EntityLifeStage.Initialized)
                continue;
            foreach (var recipe in DescribeHostedStartupFills(CompOrNull<ContainerFillComponent>(uid),
                         CompOrNull<ComputerComponent>(uid), CompOrNull<PoweredLightComponent>(uid), CompOrNull<MachineComponent>(uid)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (recipe.OnlyWhenEmpty is { } required)
                {
                    if (!_hostContainers.TryGetContainer(uid, required, out var input))
                        return false;
                    if (input.ContainedEntities.Count != 0)
                        continue;
                }
                if (recipe.Count == 0)
                    continue;
                if (recipe.Count < 0 || recipe.StackCount is <= 0 || !prototypes.Contains(recipe.Prototype) ||
                    !_hostContainers.TryGetContainer(uid, recipe.Container, out var container) ||
                    !TryHostedChildSolutions(recipe.Prototype, out var solutionManager))
                    return false;
                var children = solutionManager?.SolutionEnts ?? [];
                var allocated = (long) recipe.Count * (1 + children.Length);
                if (allocated > available - total || children.Any(child => !prototypes.Contains(child.Id)))
                    return false;
                var destination = (uid, recipe.Container);
                if (!fills.TryGetValue(destination, out var containerFill))
                {
                    containerFill = new(container.ContainedEntities.ToHashSet(), new());
                    fills.Add(destination, containerFill);
                }

                if (container is ContainerSlot && containerFill.Original.Count + containerFill.Expected.Values.Sum() + recipe.Count > 1)
                    return false;

                var item = (recipe.Prototype, recipe.StackCount);
                containerFill.Expected[item] = containerFill.Expected.GetValueOrDefault(item) + recipe.Count;
                total += (int) allocated;
            }
        }
        return true;
    }

    private bool MatchesHostedStartupFills(IReadOnlyList<EntityUid> allocations, int originalCount,
        IReadOnlyDictionary<(EntityUid Owner, string Container), HostStartupFill> fills, CancellationToken cancellationToken)
    {
        var unexpected = allocations.Skip(originalCount).ToHashSet();
        foreach (var ((owner, id), fill) in fills)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_hostContainers.TryGetContainer(owner, id, out var container) ||
                !fill.Original.IsSubsetOf(container.ContainedEntities))
                return false;
            var remaining = new Dictionary<(string Prototype, int? StackCount), int>(fill.Expected);
            foreach (var uid in container.ContainedEntities)
            {
                if (fill.Original.Contains(uid))
                    continue;
                if (!unexpected.Remove(uid) || !TryComp(uid, out MetaDataComponent? metadata) ||
                    metadata.EntityLifeStage != EntityLifeStage.MapInitialized || !metadata.EntityPaused ||
                    metadata.EntityPrototype is not { } prototype)
                    return false;
                var item = (prototype.ID, CompOrNull<StackComponent>(uid)?.Count);
                if (!remaining.TryGetValue(item, out var count))
                {
                    item.Item2 = null;
                    if (!remaining.TryGetValue(item, out count))
                        return false;
                }
                if (!MatchesHostedChildSolutions(uid, prototype.ID, unexpected, cancellationToken))
                    return false;
                if (count == 1)
                    remaining.Remove(item);
                else
                    remaining[item] = count - 1;
            }
            if (remaining.Count != 0)
                return false;
        }
        return unexpected.Count == 0;
    }

    private bool TryHostedChildSolutions(string prototypeId, out SolutionManagerComponent? manager)
    {
        manager = null;
        if (!ProtoMan.TryIndex<EntityPrototype>(prototypeId, out var prototype))
            return false;
        return !prototype.TryComp(out manager, Factory) || (manager.SolutionData.Count == 0 &&
            (manager.SolutionEnts?.Length ?? 0) <= 16);
    }

    private bool MatchesHostedChildSolutions(EntityUid owner, string prototypeId, HashSet<EntityUid> unexpected,
        CancellationToken cancellationToken)
    {
        if (!TryHostedChildSolutions(prototypeId, out var expected))
            return false;
        if (expected?.SolutionEnts is not { Length: > 0 } solutions)
            return true;
        if (!_hostContainers.TryGetContainer(owner, expected.Container, out var container) ||
            container.ContainedEntities.Count != solutions.Length)
            return false;

        var remaining = solutions.Select(solution => solution.Id).ToList();
        foreach (var uid in container.ContainedEntities)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!unexpected.Remove(uid) || !TryComp(uid, out MetaDataComponent? metadata) ||
                metadata.EntityLifeStage != EntityLifeStage.MapInitialized || !metadata.EntityPaused ||
                metadata.EntityPrototype is not { } prototype || !remaining.Remove(prototype.ID))
                return false;
        }
        return true;
    }
}
