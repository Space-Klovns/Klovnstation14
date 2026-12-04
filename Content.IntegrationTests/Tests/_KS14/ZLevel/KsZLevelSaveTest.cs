#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.ZLevel;
using Robust.Server.GameObjects;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

/// <summary>
///     A map holding a z-level can be saved and loaded back: the engine has no serializer for the linked list a
///         z-level keeps its stack in, so saving one threw.
/// </summary>
[TestFixture]
[TestOf(typeof(KsZLevelStackSerializer))]
public sealed class KsZLevelSaveTest : KsZLevelTestBase
{
    private static readonly ResPath SavedStack = new("/ks_zlevel_save_test/stack.yml");

    private const float LowerDepth = 1.5f;
    private const float UpperDepth = 2.5f;
    private const float TopDepth = 3.5f;

    /// <summary>
    ///     Three stacked z-levels, each with a depth of its own to tell them apart by: lower, upper, top.
    /// </summary>
    private async Task<(EntityUid Lower, EntityUid Upper, EntityUid Top)> CreateTallStack()
    {
        var stack = await CreateStack(gravity: false);
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var mapSystem = entManager.System<SharedMapSystem>();
        var zLevelSystem = entManager.System<KsZLevelSystem>();

        EntityUid topMapUid = default;
        await server.WaitPost(() =>
        {
            topMapUid = mapSystem.CreateMap();
            entManager.EnsureComponent<KsZLevelComponent>(topMapUid);
            Assert.That(zLevelSystem.AddZLevelDirectlyAbove(stack.UpperMapUid, topMapUid), Is.True,
                "precondition: the top z-level joined the stack");

            zLevelSystem.SetDepth(stack.LowerMapUid, LowerDepth);
            zLevelSystem.SetDepth(stack.UpperMapUid, UpperDepth);
            zLevelSystem.SetDepth(topMapUid, TopDepth);
        });

        return (stack.LowerMapUid, stack.UpperMapUid, topMapUid);
    }

    private async Task<HashSet<Entity<MapComponent>>> SaveAndLoad(params EntityUid[] saved)
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var mapLoader = entManager.System<MapLoaderSystem>();
        var resourceManager = server.ResolveDependency<IResourceManager>();

        HashSet<Entity<MapComponent>>? loadedMaps = null;
        await server.WaitAssertion(() =>
        {
            resourceManager.UserData.CreateDir(SavedStack.Directory);

            Assert.That(mapLoader.TrySaveGeneric(saved.ToHashSet(), SavedStack, out _), Is.True, "the maps saved");
            Assert.That(mapLoader.TryLoadGeneric(SavedStack, out var result), Is.True, "and loaded back");
            loadedMaps = result!.Maps;
        });

        return loadedMaps!;
    }

    /// <summary>
    ///     The depths of a z-level's stack, bottom first: which z-levels, in what order, the stack holds.
    /// </summary>
    private List<float> StackDepths(EntityUid zLevelUid)
    {
        var entManager = Pair.Server.ResolveDependency<IEntityManager>();
        var stack = new List<Entity<KsZLevelComponent>>();
        Assert.That(entManager.System<KsZLevelSystem>().TryGetStack(zLevelUid, stack), Is.True, "it is a z-level");
        return stack.Select(member => member.Comp.Depth).ToList();
    }

    /// <summary>
    ///     A whole stack, saved together, comes back as one stack: the same members, in the same order, with the same
    ///         depths, every one pointing at one shared list as the system requires.
    /// </summary>
    [Test]
    public async Task ASavedStackLoadsBackLinked()
    {
        var (lower, upper, top) = await CreateTallStack();
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();

        var loadedMaps = await SaveAndLoad(lower, upper, top);

        await server.WaitAssertion(() =>
        {
            Assert.That(loadedMaps, Has.Count.EqualTo(3), "the file holds the three maps");

            var loadedComponents = loadedMaps.Select(map => entManager.GetComponent<KsZLevelComponent>(map.Owner)).ToList();
            Assert.That(loadedComponents.Select(component => component.AssociatedStack).Distinct().Count(), Is.EqualTo(1),
                "every loaded z-level points at the same list, not at one copy each");

            var anyLoaded = loadedMaps.First().Owner;
            Assert.That(StackDepths(anyLoaded), Is.EqualTo(new[] { LowerDepth, UpperDepth, TopDepth }),
                "the stack kept its members, their order and their depths");

            foreach (var component in loadedComponents)
            {
                Assert.That(component.Node.List, Is.SameAs(component.AssociatedStack), "and each one's node is in that list");
                Assert.That(component.Node.Value.Comp, Is.SameAs(component), "as itself");
            }

            // Not the stack it was saved from.
            var originalMembers = new List<Entity<KsZLevelComponent>>();
            entManager.System<KsZLevelSystem>().TryGetStack(lower, originalMembers);
            Assert.That(originalMembers.Select(member => member.Owner), Is.EquivalentTo(new[] { lower, upper, top }),
                "the stack it was saved from is as it was");
            Assert.That(loadedMaps.Select(map => map.Owner), Does.Not.Contain(lower).And.Not.Contain(upper).And.Not.Contain(top),
                "and is not what was loaded");
        });
    }

    /// <summary>
    ///     One z-level of a stack saved on its own is saved without the others, which are not in the file: it comes back
    ///         as a stack of one, with its own depth, and nothing is logged for the links left out.
    /// </summary>
    [Test]
    public async Task OneSavedAloneLoadsBackWithoutTheOthers()
    {
        var (_, upper, _) = await CreateTallStack();
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();

        var loadedMaps = await SaveAndLoad(upper);

        await server.WaitAssertion(() =>
        {
            Assert.That(loadedMaps, Has.Count.EqualTo(1));
            var loaded = loadedMaps.Single().Owner;
            Assert.That(StackDepths(loaded), Is.EqualTo(new[] { UpperDepth }), "on its own, with the depth it had");
            Assert.That(entManager.GetComponent<KsZLevelComponent>(loaded).Node.List,
                Is.SameAs(entManager.GetComponent<KsZLevelComponent>(loaded).AssociatedStack));
        });
    }

    /// <summary>
    ///     Part of a stack saved together: the pair come back linked, and nothing of the rest.
    /// </summary>
    [Test]
    public async Task APairSavedFromAStackLoadsBackAsAPair()
    {
        var (lower, _, top) = await CreateTallStack();
        var server = Pair.Server;

        var loadedMaps = await SaveAndLoad(lower, top);

        await server.WaitAssertion(() =>
        {
            Assert.That(loadedMaps, Has.Count.EqualTo(2));
            Assert.That(StackDepths(loadedMaps.First().Owner), Is.EqualTo(new[] { LowerDepth, TopDepth }),
                "the two that were saved, in order, with the middle one left out");
        });
    }

    /// <summary>
    ///     A z-level that was never linked to anything saves as a lone one and loads back as one: the single-member stack
    ///         every z-level starts with has to survive the trip too.
    /// </summary>
    [Test]
    public async Task ALoneZLevelRoundTrips()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var mapSystem = entManager.System<SharedMapSystem>();

        EntityUid mapUid = default;
        await server.WaitPost(() =>
        {
            mapUid = mapSystem.CreateMap();
            entManager.EnsureComponent<KsZLevelComponent>(mapUid);
            entManager.System<KsZLevelSystem>().SetDepth(mapUid, UpperDepth);
        });

        var loadedMaps = await SaveAndLoad(mapUid);

        await server.WaitAssertion(() =>
        {
            Assert.That(StackDepths(loadedMaps.Single().Owner), Is.EqualTo(new[] { UpperDepth }));
        });
    }
}
