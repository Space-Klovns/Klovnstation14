#nullable enable
using System;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Gravity;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Where Flood structures can be aimed, what keeps them out, and what sets off the ones that lie in wait.
/// </summary>
[TestOf(typeof(KsSharedFloodBuildingSystem))]
public sealed class KsFloodBuildTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private const int Size = 8;
    private const float BuildRange = 2f;
    private const float TrapSpacing = 1f;
    private const int TrapCrowdLimit = 3;
    private const int FirstLaySeconds = 1;

    [TestPrototypes]
    private static readonly string Prototypes = @$"
- type: entity
  parent: KsFloodConstructor
  id: KsTestFloodBuildConstructor
  components:
  - type: KsFloodBuilder
    range: {BuildRange}
    recovery: 0
  # Never lays by itself during a test.
  - type: KsFloodAutoBuilder
    minFirstLay: 3600
    maxFirstLay: 3600

- type: entity
  parent: KsTestFloodBuildConstructor
  id: KsTestFloodAutoBuildConstructor
  components:
  - type: KsFloodAutoBuilder
    minFirstLay: {FirstLaySeconds}
    maxFirstLay: {FirstLaySeconds}
    carpetLaying:
      interval: 1
      tiles: 1
      limit: 10
      range: 4

- type: entity
  parent: KsFloodSporeTrap
  id: KsTestFloodBuildSporeTrap
  components:
  - type: StepTrigger
    requiredTriggeredSpeed: 0
    stepOn: true
  # Swells for longer than any test runs, so a set off trap is still there to be read.
  - type: KsFloodSporeTrap
    swellTime: 60
    crowdLimit: {TrapCrowdLimit}
    crowdRadius: 3
    minSpacing: {TrapSpacing}

- type: entity
  parent: KsFloodActionGrowth
  id: KsTestFloodBuildActionGrowth
  components:
  # Outlasts the test, so the cooldown is still running when it is looked at.
  - type: Action
    useDelay: 600

- type: entity
  parent: KsFloodOverseer
  id: KsTestFloodBuildOverseer
  components:
  # Added to the inherited actions, so the live growth action is granted beside this one.
  - type: ActionGrant
    actions:
    - KsTestFloodBuildActionGrowth
  - type: KsFloodBuilder
    range: {BuildRange}
    recovery: 0
";

    private static readonly EntProtoId Constructor = "KsTestFloodBuildConstructor";
    private readonly EntProtoId _autoConstructor = "KsTestFloodAutoBuildConstructor";
    private static readonly EntProtoId Wall = "KsFloodWall";
    private static readonly EntProtoId Carpet = "KsFloodCarpet";
    private static readonly EntProtoId Spores = "KsTestFloodBuildSporeTrap";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Monkey = "MobMonkey";
    private static readonly EntProtoId StationWall = "WallSolid";

    private readonly string Lattice = "Lattice";

    private Entity<MapGridComponent> _grid;
    private EntityUid _builderUid;

    private async Task CreateRoom(EntProtoId? builder = null)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _grid = map.Grid;
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x <= Size; x++)
            {
                for (var y = -1; y <= 1; y++)
                    maps.SetTile(_grid, new Vector2i(x, y), map.Tile.Tile);
            }

            // Nobody weightless steps on anything.
            var gravityComponent = SEntMan.EnsureComponent<GravityComponent>(_grid);
            gravityComponent.Enabled = true;
            gravityComponent.Inherent = true;
            SEntMan.Dirty(_grid.Owner, gravityComponent);

            _builderUid = SSpawnAtPosition(builder ?? Constructor, At(0, 0));
        });
    }

    private EntityCoordinates At(float x, float y)
        => new(_grid, new Vector2(x + 0.5f, y + 0.5f));

    private bool Build(EntProtoId prototype, EntityCoordinates target)
    {
        var ev = new KsFloodBuildActionEvent
        {
            Performer = _builderUid,
            Prototype = prototype.Id,
            Target = target,
        };
        SEntMan.EventBus.RaiseLocalEvent(_builderUid, ev);
        return ev.Handled;
    }

    [Test]
    public async Task BuildsWhereAimedWithinRangeAndReach()
    {
        await CreateRoom();
        await Server.WaitAssertion(() =>
        {
            var far = (int)BuildRange + 1;
            Assert.That(Build(Wall, At(far, 0)), Is.False, "Built out of range.");

            var stationWallUid = SSpawnAtPosition(StationWall, At(1, 0));
            Assert.That(Build(Wall, At(1.9f, 0f)), Is.False, "Built through a wall.");
            SEntMan.DeleteEntity(stationWallUid);
            // The click is in range, though the middle of its tile is not.
            Assert.That(Build(Wall, At(1.6f, 1f)), Is.True, "A click in range was refused.");

            Assert.That(Build(Wall, At(0, 1)), Is.True);
            var query = SEntMan.EntityQueryEnumerator<KsFloodBiomassComponent, TransformComponent, MetaDataComponent>();
            var walls = 0;
            while (query.MoveNext(out _, out _, out var transformComponent, out var metaDataComponent))
            {
                if (metaDataComponent.EntityPrototype?.ID != Wall.Id)
                    continue;

                walls++;
                Assert.That(transformComponent.Coordinates.Position, Is.AnyOf(At(0, 1).Position, At(2, 1).Position));
            }

            Assert.That(walls, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ALoneTrapTooCloseIsNotCalledACrowd()
    {
        await CreateRoom();
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<KsFloodBuildingSystem>();
            Entity<KsFloodBuilderComponent> builder = (_builderUid, SComp<KsFloodBuilderComponent>(_builderUid));
            var target = At(1, 0).Offset(new Vector2(TrapSpacing / 2f, 0f));
            string? Refusal() => system.GetTargetRefusal(builder, _builderUid, Spores.Id, target, out _, out _, out _)?.Id;

            SSpawnAtPosition(Spores, At(1, 0));
            Assert.That(Refusal(), Is.EqualTo("ks-flood-refused-trap-close"));

            for (var i = 1; i < TrapCrowdLimit; i++)
                SSpawnAtPosition(Spores, At(1, 0));

            Assert.That(Refusal(), Is.EqualTo("ks-flood-refused-crowded"));
        });
    }

    [Test]
    public async Task AutonomousBuildersStillLayCarpet()
    {
        await CreateRoom(_autoConstructor);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Count<KsFloodCarpetComponent>(), Is.Zero));
        await Pair.RunSeconds(FirstLaySeconds + 2f);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Count<KsFloodCarpetComponent>(), Is.Not.Zero));
    }

    [Test]
    public async Task OnlyBlockingStructuresCareWhoIsInTheWay()
    {
        await CreateRoom();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Build(Wall, At(0, 0)), Is.False, "Built a wall onto the builder.");

            var corpse = SSpawnAtPosition(Human, At(1, 0));
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            Assert.That(Build(Wall, At(1, 0)), Is.False, "Built a wall onto a corpse.");

            Assert.That(Build(Carpet, At(1, 0)), Is.True, "A mob kept carpet off its tile.");
        });
    }

    [Test]
    public async Task SporeTrapsLieWhereAimedAndDoNotStack()
    {
        await CreateRoom();
        var aimed = default(EntityCoordinates);
        EntityUid trap = default;
        await Server.WaitAssertion(() =>
        {
            aimed = At(1.3f, 0.2f);
            Assert.That(Build(Spores, aimed), Is.True);
            var query = SEntMan.EntityQueryEnumerator<KsFloodSporeTrapComponent>();
            Assert.That(query.MoveNext(out trap, out _), Is.True);
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(trap), "The loose trap was removed.");
            Assert.That(SComp<TransformComponent>(trap).Coordinates.Position, Is.EqualTo(aimed.Position));
            Assert.That(SComp<TransformComponent>(trap).Anchored, Is.False);

            Assert.That(Build(Wall, At(1, 0)), Is.False, "Built a wall into a trap.");
            Assert.That(Build(Spores, aimed.Offset(new Vector2(-TrapSpacing * 0.8f, 0f))), Is.False, "Traps stacked.");
            Assert.That(Build(Spores, aimed.Offset(new Vector2(-TrapSpacing * 1.1f, 0f))), Is.True);

            // A lattice is no floor, though a loose entity stays on the grid over one.
            var lattice = Server.ResolveDependency<ITileDefinitionManager>()[Lattice];
            SEntMan.System<SharedMapSystem>().SetTile(_grid, new Vector2i(1, 0), new Tile(lattice.TileId));
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(trap), Is.False, "The trap floats."));
    }

    [Test]
    public async Task AnyLivingMobOutsideTheHiveSetsOffSporeTraps()
    {
        await CreateRoom();
        EntityUid living = default;
        EntityUid dead = default;
        EntityUid form = default;
        await Server.WaitPost(() =>
        {
            living = SSpawnAtPosition(Spores, At(2, 0));
            dead = SSpawnAtPosition(Spores, At(4, 0));
            form = SSpawnAtPosition(Spores, At(6, 0));

            SSpawnAtPosition(Monkey, At(2, 0));
            var corpse = SSpawnAtPosition(Monkey, At(4, 0));
            SEntMan.System<MobStateSystem>().ChangeMobState(corpse, MobState.Dead);
            SSpawnAtPosition(Constructor, At(6, 0));
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsFloodSporeTrapComponent>(living).BurstAt, Is.Not.Null, "A monkey did not set it off.");
            Assert.That(SComp<KsFloodSporeTrapComponent>(dead).BurstAt, Is.Null, "A corpse set it off.");
            Assert.That(SComp<KsFloodSporeTrapComponent>(form).BurstAt, Is.Null, "The hive set it off.");
        });
    }
}

[TestOf(typeof(KsSharedFloodBuildingSystem))]
public sealed class KsFloodOverseerBuildTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "KsTestFloodBuildOverseer";

    [Test]
    public async Task OverseerBuildsByItsViewNotItsBody()
    {
        // Further from the body than the pinned build range of 2.
        const int Distance = 6;

        await Server.WaitPost(() =>
        {
            var grid = MapData.Grid;
            var tile = MapSystem.TileIndicesFor(grid, grid.Comp, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            for (var x = 0; x <= Distance + 1; x++)
                MapSystem.SetTile(grid, tile + new Vector2i(x, 0), MapData.Tile.Tile);

            SEntMan.SpawnAtPosition("KsFloodCarpet", MapSystem.GridTileToLocal(grid, grid.Comp, tile));
            SEntMan.SpawnAtPosition("KsFloodCarpet", MapSystem.GridTileToLocal(grid, grid.Comp, tile + new Vector2i(Distance, 0)));
        });
        await RunTicks(15);
        await RequestAction(action => action is KsFloodViewActionEvent);

        NetEntity growth = default;
        NetCoordinates target = default;
        NetCoordinates beyond = default;
        await Server.WaitAssertion(() =>
        {
            var overseerComponent = SEntMan.GetComponent<KsFloodOverseerComponent>(SPlayer);
            Assert.That(overseerComponent.Viewing, Is.True);
            var body = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            Transform.SetCoordinates(overseerComponent.View!.Value, body.Offset(new Vector2(Distance, 0f)));
            target = SEntMan.GetNetCoordinates(body.Offset(new Vector2(Distance + 1, 0f)));
            // In range of the body and out of range of the view.
            beyond = SEntMan.GetNetCoordinates(body.Offset(new Vector2(1f, 0f)));

            var actions = SEntMan.System<SharedActionsSystem>();
            growth = SEntMan.GetNetEntity(actions.GetActions(SPlayer).Single(a =>
                SEntMan.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "KsTestFloodBuildActionGrowth").Owner);
        });
        await RunTicks(15);
        await RequestAction(growth, beyond);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedActionsSystem>().IsCooldownActive(
                SEntMan.GetComponent<ActionComponent>(SEntMan.GetEntity(growth))), Is.False, "Built far from the view."));
        await RequestAction(growth, target);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedActionsSystem>().IsCooldownActive(
                SEntMan.GetComponent<ActionComponent>(SEntMan.GetEntity(growth))), Is.True, "Nothing was built by the view."));
    }
}
