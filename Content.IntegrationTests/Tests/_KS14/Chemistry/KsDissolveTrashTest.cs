#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Chemistry.TileReactions;
using Content.Server.Fluids.EntitySystems;
using Content.Server._KS14.Chemistry.TileReactions;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     Space cleaner dissolves the loose trash on the tile it lands on (<see cref="KsDissolveTrashTileReaction"/>,
///         added to the reagent by <c>Partials/cleaning.yml</c>): only loose trash, never what is held in a container, living
///         mobs, or items holding reagents.
/// </summary>
[TestOf(typeof(KsDissolveTrashTileReaction))]
public sealed class KsDissolveTrashTest : GameTest
{
    private static readonly ProtoId<ReagentPrototype> SpaceCleaner = "SpaceCleaner";
    private static readonly ProtoId<ReagentPrototype> Water = "Water";
    private static readonly EntProtoId Pistol = "WeaponPistolMk58";
    private static readonly EntProtoId Cartridge = "CartridgePistol";

    private readonly ProtoId<ReactiveGroupPrototype> _stainGroup = "KsStainCleaning";
    private readonly EntProtoId _trash = "KsDissolveTrashTestTrash";
    private readonly EntProtoId _item = "KsDissolveTrashTestItem";
    private readonly EntProtoId _anchoredTrash = "KsDissolveTrashTestAnchoredTrash";
    private readonly EntProtoId _mob = "KsDissolveTrashTestMob";
    private readonly EntProtoId _box = "KsDissolveTrashTestBox";
    private readonly EntProtoId _bottle = "KsDissolveTrashTestBottle";
    private readonly EntProtoId _emptyBottle = "KsDissolveTrashTestEmptyBottle";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsDissolveTrashTestTrash
  components:
  - type: Item
  - type: Tag
    tags: [ Trash ]

- type: entity
  id: KsDissolveTrashTestItem
  components:
  - type: Item

- type: entity
  id: KsDissolveTrashTestAnchoredTrash
  parent: KsDissolveTrashTestTrash
  components:
  - type: Physics
    bodyType: Static

- type: entity
  id: KsDissolveTrashTestMob
  parent: KsDissolveTrashTestTrash
  components:
  - type: MobState

- type: entity
  id: KsDissolveTrashTestBox
  parent: KsDissolveTrashTestTrash
  components:
  - type: ContainerContainer
    containers:
      contents: !type:Container

- type: entity
  id: KsDissolveTrashTestEmptyBottle
  parent: KsDissolveTrashTestTrash
  components:
  - type: SolutionManager
    solutions: null
    solutionData:
      bottle:
        maxVol: 10

- type: entity
  id: KsDissolveTrashTestBottle
  parent: KsDissolveTrashTestEmptyBottle
";

    private FixedPoint2 Cost(IPrototypeManager protoMan)
    {
        foreach (var reaction in protoMan.Index(SpaceCleaner).TileReactions)
        {
            if (reaction is KsDissolveTrashTileReaction dissolve)
                return dissolve.DissolveCost;
        }

        Assert.Fail("space cleaner has no trash dissolving tile reaction");
        return FixedPoint2.Zero;
    }

    [Test]
    public async Task SpaceCleanerDissolvesLooseTrashOnlyAndStopsWhenItRunsOut()
    {
        var testMap = await Pair.CreateTestMap();
        var trash = new List<EntityUid>();
        var item = EntityUid.Invalid;
        var anchored = EntityUid.Invalid;
        var cost = FixedPoint2.Zero;
        var used = FixedPoint2.Zero;

        await Server.WaitPost(() =>
        {
            cost = Cost(SProtoMan);
            for (var i = 0; i < 3; i++)
                trash.Add(SEntMan.SpawnEntity(_trash, testMap.GridCoords));
            item = SEntMan.SpawnEntity(_item, testMap.GridCoords);
            anchored = SEntMan.SpawnEntity(_anchoredTrash, testMap.GridCoords);
            SEntMan.System<SharedTransformSystem>().AnchorEntity(anchored);

            // enough for two of the three
            used = SProtoMan.Index(SpaceCleaner).ReactionTile(testMap.Tile, cost * 2 + cost / 2, SEntMan, null);
            Assert.That(SEntMan.System<SharedTransformSystem>().GetMapCoordinates(item).MapId, Is.EqualTo(testMap.MapId));
        });
        await Pair.RunTicksSync(2); // queued deletion

        await Server.WaitAssertion(() =>
        {
            var gone = trash.Count(uid => !SEntMan.EntityExists(uid));
            Assert.That(gone, Is.EqualTo(2), "the cleaner did not dissolve exactly what it could pay for");
            Assert.That(used, Is.EqualTo(cost * 2), "the reaction did not spend what it dissolved");
            Assert.That(SEntMan.EntityExists(item), "a non-trash item was dissolved");
            Assert.That(SEntMan.EntityExists(anchored), "anchored trash was dissolved");
        });
    }

    [Test]
    public async Task OtherReagentsLeaveTrashAlone()
    {
        var testMap = await Pair.CreateTestMap();
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(_trash, testMap.GridCoords);
            SProtoMan.Index(Water).ReactionTile(testMap.Tile, FixedPoint2.New(50), SEntMan, null);
        });
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(uid), "water dissolved trash"));
    }

    [Test]
    public async Task PouredSpaceCleanerDissolvesTrash()
    {
        var testMap = await Pair.CreateTestMap();
        var uid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(_trash, testMap.GridCoords);
            SEntMan.System<PuddleSystem>().TrySpillAt(testMap.Tile,
                new Solution(SpaceCleaner.Id, FixedPoint2.New(20)), out _, sound: false);
        });
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(uid), Is.False, "poured space cleaner left the trash"));
    }

    [Test]
    public async Task SpaceCleanerLeavesWhatItMustNotDissolve()
    {
        var testMap = await Pair.CreateTestMap();
        var mob = EntityUid.Invalid;
        var box = EntityUid.Invalid;
        var held = EntityUid.Invalid;
        var bottle = EntityUid.Invalid;
        var emptyBottle = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var containers = SEntMan.System<SharedContainerSystem>();
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            mob = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
            box = SEntMan.SpawnEntity(_box, testMap.GridCoords);
            held = SEntMan.SpawnEntity(_trash, testMap.GridCoords);
            Assert.That(containers.Insert(held, containers.GetContainer(box, "contents")), "the box did not take the trash");
            bottle = SEntMan.SpawnEntity(_bottle, testMap.GridCoords);
            emptyBottle = SEntMan.SpawnEntity(_emptyBottle, testMap.GridCoords);
            Assert.That(solutions.TryGetSolution(bottle, "bottle", out var solution), "the bottle has no solution");
            solutions.TryAddReagent(solution!.Value, Water.Id, FixedPoint2.New(5), out _);

            // plenty, so that running out cannot be what spared them
            SProtoMan.Index(SpaceCleaner).ReactionTile(testMap.Tile, FixedPoint2.New(100), SEntMan, null);
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(mob), "a living mob was dissolved");
            Assert.That(SEntMan.EntityExists(held), "trash held in a container was dissolved");
            Assert.That(SEntMan.EntityExists(box), "a container holding something was dissolved");
            Assert.That(SEntMan.EntityExists(bottle), "an item holding reagents was dissolved");
            Assert.That(SEntMan.EntityExists(emptyBottle), Is.False, "an empty reagent holder is litter and should dissolve");
        });
    }

    [Test]
    public async Task SpaceCleanerDissolvesAFiredCasing()
    {
        var testMap = await Pair.CreateTestMap();
        var casings = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            // A floor around the gun, so the ejected casing lands on the grid rather than in space.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -3; x <= 5; x++)
            {
                for (var y = -3; y <= 3; y++)
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), new Tile(1));
            }

            var gun = SEntMan.SpawnEntity(Pistol, testMap.GridCoords);
            var cartridge = SEntMan.SpawnEntity(Cartridge, testMap.GridCoords);
            SEntMan.System<SharedGunSystem>().Shoot((gun, SEntMan.GetComponent<GunComponent>(gun)), cartridge,
                new EntityCoordinates(testMap.Grid.Owner, 0.5f, 0.5f),
                new EntityCoordinates(testMap.Grid.Owner, 5.5f, 0.5f), out _);
        });
        // Let the entity lookup see the casing that the shot spawned before the cleaner queries the tile.
        await Pair.RunTicksSync(1);
        await Server.WaitPost(() =>
        {
            var query = SEntMan.AllEntityQueryEnumerator<CartridgeAmmoComponent>();
            while (query.MoveNext(out var uid, out var cartridgeAmmo))
            {
                if (cartridgeAmmo.Spent)
                    casings.Add(uid);
            }

            Assert.That(casings, Is.Not.Empty, "no spent casing to dissolve");
            // On the tile each casing lies on, wherever the ejection put it.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            foreach (var casing in casings)
            {
                var tile = mapSystem.GetTileRef(testMap.Grid, SEntMan.GetComponent<TransformComponent>(casing).Coordinates);
                SProtoMan.Index(SpaceCleaner).ReactionTile(tile, FixedPoint2.New(100), SEntMan, null);
            }
        });
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            foreach (var casing in casings)
                Assert.That(SEntMan.EntityExists(casing), Is.False, "the cleaner left a fired casing");
        });
    }

    [Test]
    public async Task SpaceCleanerPartialKeepsUpstreamAndForkData()
    {
        await Server.WaitAssertion(() =>
        {
            var reagent = SProtoMan.Index(SpaceCleaner);
            Cost(SProtoMan);
            Assert.That(reagent.TileReactions.OfType<CleanTileReaction>().Any(), "upstream's tile clean reaction was lost");
            Assert.That(reagent.TileReactions.OfType<CleanDecalsReaction>().Any(), "upstream's decal clean reaction was lost");
            Assert.That(reagent.ReactiveEffects, Does.ContainKey(_stainGroup), "the other fork partial was lost");
        });
    }

    /// <summary>
    ///     Two splashes can reach a tile in one tick, and trash is dissolved once.
    /// </summary>
    [Test]
    public async Task TrashIsPaidForOnce()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            SEntMan.SpawnEntity(_trash, testMap.GridCoords);
            var tile = SEntMan.System<SharedMapSystem>().GetTileRef(testMap.Grid, testMap.GridCoords);
            var reaction = new KsDissolveTrashTileReaction();
            var reagent = SProtoMan.Index(SpaceCleaner);

            Assert.That(reaction.TileReact(tile, reagent, reaction.DissolveCost, SEntMan, null), Is.EqualTo(reaction.DissolveCost), "it should be dissolved");
            Assert.That(reaction.TileReact(tile, reagent, reaction.DissolveCost, SEntMan, null), Is.EqualTo(FixedPoint2.Zero), "and not paid for again");
        });
    }
}
