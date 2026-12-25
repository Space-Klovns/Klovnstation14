#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.IntegrationTests.Tests._KS14.Extraction;
using Content.Server._KS14.ZLevel.Mapping;
using Content.Server.Administration.Managers;
using Content.Server.Mapping;
using Content.Shared._KS14.ZLevel;
using Content.Shared._KS14.ZLevel.Mapping;
using Content.Server._KS14.ZLevel.Environment;
using Content.Shared.Gravity;
using Content.Shared.Parallax;
using Robust.Server.GameObjects;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

/// <summary>
///     What a mapper's requests to the z-level mapping tools do: each is raised by the client, as the window will, and
///         answered by <see cref="KsZLevelMappingSystem"/>. The maps are paused and not map-initialised, as the maps being
///         mapped on are.
/// </summary>
[TestFixture]
[TestOf(typeof(KsZLevelMappingSystem))]
public sealed class KsZLevelMappingTest : KsZLevelTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const float StartingDepth = 1.75f;
    private static readonly ResPath SavedStack = new("/ks_zlevel_mapping_test/stack.yml");

    /// <summary>
    ///     A lone z-level the way mapping makes one, with the pooled player standing on it.
    /// </summary>
    private sealed record Mapped(EntityUid MapUid, MapId MapId, EntityUid PlayerUid);

    private KsZLevelSystem ZLevels => Server.EntMan.System<KsZLevelSystem>();

    private async Task<Mapped> CreateMappedMap()
    {
        Mapped? mapped = null;
        await Server.WaitPost(() =>
        {
            var mapSystem = Server.EntMan.System<SharedMapSystem>();
            var mapUid = mapSystem.CreateMap(out var mapId, runMapInit: false);
            mapSystem.SetPaused(mapUid, true);

            Server.EntMan.EnsureComponent<KsZLevelComponent>(mapUid);
            ZLevels.SetDepth(mapUid, StartingDepth);

            // Something the new levels can be seen to copy.
            Server.EntMan.EnsureComponent<GravityComponent>(mapUid).Enabled = true;

            var playerUid = Server.EntMan.SpawnEntity(null, new MapCoordinates(new Vector2(3f, 4f), mapId));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, playerUid);
            mapped = new Mapped(mapUid, mapId, playerUid);
        });

        return mapped!;
    }

    private async Task Send(EntityEventArgs ev)
    {
        await Client.WaitPost(() => Client.ResolveDependency<IEntityNetworkManager>().SendSystemNetworkMessage(ev));
        await Pair.RunTicksSync(5);
    }

    private NetEntity Net(EntityUid uid) => Server.EntMan.GetNetEntity(uid);

    /// <summary>
    ///     The maps of <paramref name="mapUid"/>'s stack, bottom first.
    /// </summary>
    private List<EntityUid> Stack(EntityUid mapUid)
    {
        var members = new List<Entity<KsZLevelComponent>>();
        ZLevels.TryGetStack(mapUid, members);
        return members.Select(member => member.Owner).ToList();
    }

    private EntityUid MapOf(EntityUid uid) => Server.EntMan.GetComponent<TransformComponent>(uid).MapUid!.Value;

    [Test]
    public async Task AddingSomethingThatIsNoMapAsAZLevelIsRefused()
    {
        var mapped = await CreateMappedMap();
        // A shell of its own: the pair's fails the test on any error the command writes.
        var shell = new KsRaidAdminCommandsTest.RecordingShell(Server.ResolveDependency<IConsoleHost>(), null);
        string[] args = [mapped.MapUid.Id.ToString(), mapped.PlayerUid.Id.ToString()];
        await Server.WaitPost(() => shell.ConsoleHost.AvailableCommands["zlevel_add"].Execute(shell, string.Empty, args));

        await Server.WaitAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(shell.Lines.Any(line => line.Error), "the command should say why");
            Assert.That(Server.EntMan.HasComponent<KsZLevelComponent>(mapped.PlayerUid), Is.False);
        }));
    }

    [Test]
    public async Task CreateLevelAboveAndBelowLinksPausedUninitialisedLevelsWithTheEnvironment()
    {
        var mapped = await CreateMappedMap();

        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        var afterAbove = Stack(mapped.MapUid);
        Assert.That(afterAbove, Has.Count.EqualTo(2), "a level was made and joined the stack");
        var above = afterAbove[1];
        Assert.That(afterAbove[0], Is.EqualTo(mapped.MapUid), "and it is the one above");

        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: false));
        var afterBelow = Stack(mapped.MapUid);
        Assert.That(afterBelow, Has.Count.EqualTo(3), "a second level was made");
        Assert.That(afterBelow[0], Is.Not.EqualTo(mapped.MapUid), "this one under the first");
        Assert.That(afterBelow[1], Is.EqualTo(mapped.MapUid));
        var below = afterBelow[0];

        await Server.WaitAssertion(() =>
        {
            var mapSystem = Server.EntMan.System<SharedMapSystem>();
            foreach (var created in new[] { above, below })
            {
                var createdMapId = Server.EntMan.GetComponent<MapComponent>(created).MapId;
                Assert.That(mapSystem.IsInitialized(created), Is.False, "a level made while mapping is not map-initialised");
                Assert.That(mapSystem.IsPaused(createdMapId), Is.True, "it is paused, as the map it was made from is");
                Assert.That(Server.EntMan.HasComponent<GravityComponent>(created), Is.True,
                    "it has the environment of the map it was made from");
            }
        });
    }

    [Test]
    public async Task CreateLevelMovesTheRequesterOntoItAtTheSamePosition()
    {
        var mapped = await CreateMappedMap();

        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));

        await Server.WaitAssertion(() =>
        {
            var created = Stack(mapped.MapUid)[1];
            Assert.That(MapOf(mapped.PlayerUid), Is.EqualTo(created), "the requester is on the new level");
            Assert.That(Server.EntMan.System<TransformSystem>().GetWorldPosition(mapped.PlayerUid), Is.EqualTo(new Vector2(3f, 4f)),
                "at the position they were at");
        });
    }

    [Test]
    public async Task JumpMovesTheRequesterToTheOtherLevelKeepingTheirPosition()
    {
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        Assert.That(MapOf(mapped.PlayerUid), Is.Not.EqualTo(mapped.MapUid), "precondition: standing on the new level");

        await Send(new KsZLevelMappingJumpEvent(Net(mapped.MapUid)));

        Assert.That(MapOf(mapped.PlayerUid), Is.EqualTo(mapped.MapUid), "back on the level asked for");
        Assert.That(Server.EntMan.System<TransformSystem>().GetWorldPosition(mapped.PlayerUid), Is.EqualTo(new Vector2(3f, 4f)));
    }

    [Test]
    public async Task MoveLevelSwapsWithTheNeighbourAndStopsAtTheEnd()
    {
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        var original = Stack(mapped.MapUid);

        await Send(new KsZLevelMappingMoveLevelEvent(Net(original[0]), up: true));
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { original[1], original[0] }), "the bottom level went up");

        await Send(new KsZLevelMappingMoveLevelEvent(Net(original[0]), up: true));
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { original[1], original[0] }), "the top level cannot go further up");
    }

    [Test]
    public async Task DetachLevelLeavesTheStackAsALoneLevel()
    {
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        var created = Stack(mapped.MapUid)[1];

        await Send(new KsZLevelMappingDetachLevelEvent(Net(created)));

        Assert.That(Stack(created), Is.EqualTo(new[] { created }), "the detached level is a stack of one");
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { mapped.MapUid }), "and what it left is one too");
    }

    [Test]
    public async Task LinkLevelPutsALoneMapOnTopOfTheStackAndRefusesOneInAStack()
    {
        var mapped = await CreateMappedMap();
        EntityUid otherUid = default;
        EntityUid thirdUid = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = Server.EntMan.System<SharedMapSystem>();
            otherUid = mapSystem.CreateMap(runMapInit: false);
            thirdUid = mapSystem.CreateMap(runMapInit: false);
        });

        await Send(new KsZLevelMappingLinkLevelEvent(Net(mapped.MapUid), Net(otherUid), above: true));
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { mapped.MapUid, otherUid }),
            "a map that was not a z-level yet joined above the stack");

        await Send(new KsZLevelMappingLinkLevelEvent(Net(mapped.MapUid), Net(thirdUid), above: false));
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { thirdUid, mapped.MapUid, otherUid }), "and another under it");

        // otherUid is in a stack now: moving it into another is not a link, it would pull its stack apart.
        await Send(new KsZLevelMappingLinkLevelEvent(Net(thirdUid), Net(otherUid), above: true));
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { thirdUid, mapped.MapUid, otherUid }),
            "a map already in a stack of more than one is refused");
    }

    [Test]
    public async Task DeleteLevelMovesTheRequesterToANeighbourFirstAndRefusesALoneLevel()
    {
        var mapped = await CreateMappedMap();

        await Send(new KsZLevelMappingDeleteLevelEvent(Net(mapped.MapUid)));
        Assert.That(Server.EntMan.Deleted(mapped.MapUid), Is.False, "a level on its own is not deleted");

        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        var created = Stack(mapped.MapUid)[1];
        Assert.That(MapOf(mapped.PlayerUid), Is.EqualTo(created), "precondition: standing on the level to delete");

        await Send(new KsZLevelMappingDeleteLevelEvent(Net(created)));

        Assert.That(Server.EntMan.Deleted(created), Is.True, "the level is gone");
        Assert.That(Server.EntMan.Deleted(mapped.PlayerUid), Is.False, "and the requester went with a neighbour first");
        Assert.That(MapOf(mapped.PlayerUid), Is.EqualTo(mapped.MapUid), "the neighbour");
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { mapped.MapUid }));
    }

    [Test]
    public async Task SetDepthChangesTheDepthButNotToANonFiniteNumber()
    {
        var mapped = await CreateMappedMap();

        await Send(new KsZLevelMappingSetDepthEvent(Net(mapped.MapUid), 2.5f));
        Assert.That(Server.EntMan.GetComponent<KsZLevelComponent>(mapped.MapUid).Depth, Is.EqualTo(2.5f));

        foreach (var depth in new[] { float.PositiveInfinity, float.NegativeInfinity })
        {
            await Send(new KsZLevelMappingSetDepthEvent(Net(mapped.MapUid), depth));
            Assert.That(Server.EntMan.GetComponent<KsZLevelComponent>(mapped.MapUid).Depth, Is.EqualTo(2.5f),
                $"{depth} was refused");
        }

        // The network flushes a NaN to 0 on arrival, so it never reaches the handler as one: what it must not do is
        //      leave a NaN as the depth.
        await Send(new KsZLevelMappingSetDepthEvent(Net(mapped.MapUid), float.NaN));
        Assert.That(Server.EntMan.GetComponent<KsZLevelComponent>(mapped.MapUid).Depth,
            Is.GreaterThanOrEqualTo(KsZLevelSystem.MinimumDepth), "a NaN left the depth a number no smaller than the minimum");
    }

    [Test]
    public async Task RequestsFromAPlayerWithoutTheMappingFlagAreRefused()
    {
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        var stackBefore = Stack(mapped.MapUid);

        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().DeAdmin(ServerSession!));
        await Pair.RunTicksSync(10);

        EntityUid otherMapUid = default;
        await Server.WaitPost(() => otherMapUid = Server.EntMan.System<SharedMapSystem>().CreateMap(runMapInit: false));
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        await Send(new KsZLevelMappingMoveLevelEvent(Net(stackBefore[0]), up: true));
        await Send(new KsZLevelMappingDetachLevelEvent(Net(stackBefore[0])));
        await Send(new KsZLevelMappingLinkLevelEvent(Net(mapped.MapUid), Net(otherMapUid), above: true));
        await Send(new KsZLevelMappingSetDepthEvent(Net(mapped.MapUid), 3.5f));
        await Send(new KsZLevelMappingJumpEvent(Net(stackBefore[0])));
        await Send(new KsZLevelMappingDeleteLevelEvent(Net(stackBefore[1])));

        Assert.That(Stack(mapped.MapUid), Is.EqualTo(stackBefore), "the stack is as it was");
        Assert.That(Server.EntMan.Deleted(stackBefore[1]), Is.False, "nothing was deleted");
        Assert.That(Server.EntMan.GetComponent<KsZLevelComponent>(mapped.MapUid).Depth, Is.EqualTo(StartingDepth), "or re-depthed");
        Assert.That(MapOf(mapped.PlayerUid), Is.EqualTo(stackBefore[1]), "or moved");

        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().ReAdmin(ServerSession!));
    }

    [Test]
    public async Task SaveStackAndLoadStackRoundTripALinkedStack()
    {
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: false));
        var original = Stack(mapped.MapUid);
        var originalDepths = original.Select(uid => Server.EntMan.GetComponent<KsZLevelComponent>(uid).Depth).ToList();
        var mapId = mapped.MapId;

        var consoleHost = Server.ResolveDependency<IConsoleHost>();
        await Server.WaitPost(() =>
        {
            Server.ResolveDependency<IResourceManager>().UserData.CreateDir(SavedStack.Directory);
            consoleHost.ExecuteCommand($"zlevel_savestack {mapId} {SavedStack}");
        });

        // Only the saved one is wanted back, and a map that is still there would be saved over by its own uid.
        await Server.WaitPost(() =>
        {
            foreach (var uid in original)
                Server.EntMan.DeleteEntity(uid);
        });

        await Server.WaitPost(() => consoleHost.ExecuteCommand($"zlevel_loadstack {SavedStack}"));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var loaded = Server.EntMan.AllEntityQueryEnumerator<KsZLevelComponent>();
            var loadedUids = new List<EntityUid>();
            while (loaded.MoveNext(out var uid, out _))
                loadedUids.Add(uid);

            Assert.That(loadedUids, Has.Count.EqualTo(3), "the three levels came back");
            var loadedStack = Stack(loadedUids[0]);
            Assert.That(loadedStack, Has.Count.EqualTo(3), "linked as one stack");
            Assert.That(loadedStack.Select(uid => Server.EntMan.GetComponent<KsZLevelComponent>(uid).Depth),
                Is.EqualTo(originalDepths), "in the order they were saved");

            var mapSystem = Server.EntMan.System<SharedMapSystem>();
            foreach (var uid in loadedStack)
            {
                Assert.That(mapSystem.IsInitialized(uid), Is.False, "loaded for mapping: not map-initialised");
                Assert.That(mapSystem.IsPaused(Server.EntMan.GetComponent<MapComponent>(uid).MapId), Is.True, "and paused");
            }
        });
    }

    /// <summary>
    ///     Whether <paramref name="mapUid"/> draws a backdrop: a map without the component draws the default one.
    /// </summary>
    private bool HasBackdrop(EntityUid mapUid)
    {
        return !Server.EntMan.TryGetComponent<ParallaxComponent>(mapUid, out var parallaxComponent) ||
               parallaxComponent.Parallax != KsZLevelEnvironmentSystem.NoParallax;
    }

    private bool IsAutosaving(EntityUid uid) => Server.EntMan.System<MappingSystem>().KsIsAutosaving(uid);

    /// <summary>
    ///     Turns autosave on, as it is off in the pool, but with an interval no test runs long enough to reach.
    /// </summary>
    private async Task EnableAutosaveWithoutSaving()
    {
        await OverrideCVar(Side.Server, Content.Shared.CCVar.CCVars.AutosaveEnabled, true);
        await OverrideCVar(Side.Server, Content.Shared.CCVar.CCVars.AutosaveInterval, 3600f);
    }

    [Test]
    public async Task OnlyTheBottomLevelKeepsABackdropAsTheStackIsEdited()
    {
        var mapped = await CreateMappedMap();
        Assert.That(HasBackdrop(mapped.MapUid), "precondition: the map being mapped has a backdrop");

        // The new bottom copies it; the old one, now above it, must stop painting over it.
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: false));
        var below = Stack(mapped.MapUid)[0];
        await Server.WaitAssertion(() =>
        {
            Assert.That(HasBackdrop(below), Is.True, "a level made under the bottom takes the backdrop");
            Assert.That(HasBackdrop(mapped.MapUid), Is.False, "and the old bottom loses it");
        });

        await Send(new KsZLevelMappingMoveLevelEvent(Net(below), up: true));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Stack(mapped.MapUid)[0], Is.EqualTo(mapped.MapUid), "precondition: the two swapped");
            Assert.That(HasBackdrop(mapped.MapUid), Is.True, "moving a level changes which one has the backdrop");
            Assert.That(HasBackdrop(below), Is.False);
        });

        await Send(new KsZLevelMappingDeleteLevelEvent(Net(mapped.MapUid)));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.EntMan.Deleted(mapped.MapUid), Is.True, "precondition: the bottom was deleted");
            Assert.That(HasBackdrop(below), Is.True, "the level left at the bottom takes its backdrop");
        });
    }

    [Test]
    public async Task AutosaveFollowsTheStackWhenItsKeyLevelIsDetachedOrDeleted()
    {
        await EnableAutosaveWithoutSaving();
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        var stack = Stack(mapped.MapUid);
        await Server.WaitPost(() => Server.EntMan.System<MappingSystem>().ToggleAutosave(mapped.MapUid, "ks_zlevel_mapping_test"));

        await Send(new KsZLevelMappingDetachLevelEvent(Net(mapped.MapUid)));
        var rest = stack.Skip(1).ToList();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Stack(rest[0]), Is.EqualTo(rest), "precondition: the bottom was taken out");
            Assert.That(rest.Count(IsAutosaving), Is.EqualTo(1), "the rest of the stack is still autosaved, once");
            Assert.That(IsAutosaving(mapped.MapUid), Is.True, "and the level taken out is autosaved on its own");
        });

        var keyUid = rest.Single(IsAutosaving);
        var otherUid = rest.Single(uid => uid != keyUid);
        await Send(new KsZLevelMappingDeleteLevelEvent(Net(keyUid)));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.EntMan.Deleted(keyUid), Is.True, "precondition: the autosaved level was deleted");
            Assert.That(IsAutosaving(otherUid), Is.True, "the level left takes over the autosave");
        });
    }

    [Test]
    public async Task LinkRefusesAMapNotInTheStacksStateAndMergesAutosaves()
    {
        await EnableAutosaveWithoutSaving();
        var mapped = await CreateMappedMap();
        EntityUid runningUid = default;
        EntityUid loneUid = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = Server.EntMan.System<SharedMapSystem>();
            runningUid = mapSystem.CreateMap(runMapInit: true);
            loneUid = mapSystem.CreateMap(out var loneMapId, runMapInit: false);
            mapSystem.SetPaused(loneMapId, true);

            var mappingSystem = Server.EntMan.System<MappingSystem>();
            mappingSystem.ToggleAutosave(mapped.MapUid, "ks_zlevel_mapping_test");
            mappingSystem.ToggleAutosave(loneUid, "ks_zlevel_mapping_test_lone");
        });

        await Send(new KsZLevelMappingLinkLevelEvent(Net(mapped.MapUid), Net(runningUid), above: true));
        Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { mapped.MapUid }),
            "a running, map-initialised map is not linked into a stack being mapped");

        await Send(new KsZLevelMappingLinkLevelEvent(Net(mapped.MapUid), Net(loneUid), above: true));
        await Server.WaitAssertion(() =>
        {
            Assert.That(Stack(mapped.MapUid), Is.EqualTo(new[] { mapped.MapUid, loneUid }), "precondition: linked");
            Assert.That(IsAutosaving(loneUid), Is.False, "the stack's autosave saves it now, so its own stops");
            Assert.That(IsAutosaving(mapped.MapUid), Is.True);
        });
    }

    [Test]
    public async Task MappingAFileOfSeveralStacksAutosavesEachOfThem()
    {
        await EnableAutosaveWithoutSaving();
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));
        EntityUid loneUid = default;
        await Server.WaitPost(() => loneUid = Server.EntMan.System<SharedMapSystem>().CreateMap(runMapInit: false));
        var saved = Stack(mapped.MapUid).Append(loneUid).ToHashSet();

        await Server.WaitPost(() =>
        {
            Server.ResolveDependency<IResourceManager>().UserData.CreateDir(SavedStack.Directory);
            Assert.That(Server.EntMan.System<MapLoaderSystem>().TrySaveGeneric(saved, SavedStack, out _), "precondition: saved");
            foreach (var uid in saved)
                Server.EntMan.DeleteEntity(uid);
        });

        await Server.WaitPost(() =>
            Server.ResolveDependency<IConsoleHost>().ExecuteCommand(ServerSession, $"zlevel_mapping {SavedStack}"));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var loadedStacks = new List<List<EntityUid>>();
            var loadedLone = new List<EntityUid>();
            var maps = Server.EntMan.AllEntityQueryEnumerator<MapComponent>();
            while (maps.MoveNext(out var uid, out _))
            {
                var stack = Stack(uid);
                if (stack.Count > 1 && stack[0] == uid)
                    loadedStacks.Add(stack);
                else if (stack.Count <= 1 && Server.EntMan.HasComponent<KsZLevelComponent>(uid) == false && IsAutosaving(uid))
                    loadedLone.Add(uid);
            }

            Assert.That(loadedStacks, Has.Count.EqualTo(1), "precondition: the stack came back");
            Assert.That(loadedStacks[0].Count(IsAutosaving), Is.EqualTo(1), "the stack is autosaved");
            Assert.That(loadedLone, Has.Count.EqualTo(1), "and so is the lone map in the same file");
        });
    }

    [Test]
    public async Task AutosaveOfALevelInAStackWritesTheWholeStack()
    {
        var mapped = await CreateMappedMap();
        await Send(new KsZLevelMappingCreateLevelEvent(Net(mapped.MapUid), above: true));

        const string autosaveName = "ks_zlevel_mapping_test";
        // Off in the pool, as it writes to disk and would run in every test.
        await OverrideCVar(Side.Server, Content.Shared.CCVar.CCVars.AutosaveEnabled, true);
        await OverrideCVar(Side.Server, Content.Shared.CCVar.CCVars.AutosaveInterval, 0.01f);
        await Server.WaitPost(() => Server.EntMan.System<MappingSystem>().ToggleAutosave(mapped.MapUid, autosaveName));

        var directory = new ResPath(Content.Shared.CCVar.CCVars.AutosaveDirectory.DefaultValue).ToRootedPath() / autosaveName;
        var resourceManager = Server.ResolveDependency<IResourceManager>();
        List<ResPath> files = [];
        for (var i = 0; i < 100 && files.Count == 0; i++)
        {
            await Task.Delay(50);
            await Pair.RunTicksSync(2);
            if (resourceManager.UserData.IsDir(directory))
                files = resourceManager.UserData.DirectoryEntries(directory).Select(entry => directory / entry).ToList();
        }

        // Stop it saving again before anything is read.
        await Server.WaitPost(() => Server.EntMan.System<MappingSystem>().ToggleAutosave(mapped.MapUid, autosaveName));

        Assert.That(files, Is.Not.Empty, "the map was autosaved");
        using var reader = resourceManager.UserData.OpenText(files[0]);
        var text = reader.ReadToEnd();
        Assert.That(text.Split('\n').Count(line => line.Trim() == "- type: KsZLevel"), Is.EqualTo(2),
            "the file holds both levels of the stack, not only the one autosaved");
    }
}
