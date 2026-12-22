using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.HTN;
using Content.Server._KS14.Flood.Vents;
using Content.Shared.DoAfter;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Content.Shared._KS14.Flood.Vents;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Crawling between vents: what is checked before the infector emerges, and what nearby players are told.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFloodVentSystem))]
public sealed class KsFloodVentTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Vent = "GasVentPump";
    private static readonly EntProtoId Pipe = "GasPipeStraight";
    private static readonly EntProtoId Junction = "GasPipeFourway";

    private EntityUid _infectorUid;
    private EntityUid _entryUid;
    private EntityUid _exitUid;
    private EntityUid _otherExitUid;
    private EntityUid _disconnectedUid;
    private EntityCoordinates _start;
    private EntityCoordinates _destination;

    private KsFloodVentSystem Vents => SEntMan.System<KsFloodVentSystem>();

    /// <summary>
    /// An infector beside a vent, with two more vents on its pipe network and one that is on none.
    /// </summary>
    private async Task SetUpVents()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            for (var x = 0; x <= 2; x++)
            {
                for (var y = 0; y <= 3; y++)
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }

            EntityCoordinates At(int x, int y)
                => mapSystem.GridTileToLocal(map.Grid, map.Grid.Comp, new Vector2i(x, y));

            EntityUid Place(EntProtoId prototype, int x, int y, float degrees = 0f)
                => SEntMan.Spawn(prototype, transformSystem.ToMapCoordinates(At(x, y)), rotation: Angle.FromDegrees(degrees));

            // Vents connect to the south at rotation zero.
            _entryUid = Place(Vent, 0, 3);
            Place(Pipe, 0, 2);
            Place(Junction, 0, 1);
            _exitUid = Place(Vent, 0, 0, 180f);
            _otherExitUid = Place(Vent, 1, 1, -90f);
            _disconnectedUid = Place(Vent, 2, 0);
            _start = At(1, 3);
            _destination = At(0, 0);
            _infectorUid = SSpawnAtPosition(Infector, _start);
            SEntMan.RemoveComponent<HTNComponent>(_infectorUid);
        });

        // Let the normal node system join the pipes, as with placed station vents.
        await Pair.RunTicksSync(5);
    }

    private bool IsInfectorAt(EntityCoordinates coordinates)
        => SEntMan.System<SharedTransformSystem>()
            .InRange(SEntMan.GetComponent<TransformComponent>(_infectorUid).Coordinates, coordinates, 0.2f);

    [Test]
    public async Task OutletsAreOfferedNearestFirstInTheirOwnCategory()
    {
        await SetUpVents();
        await Server.WaitAssertion(() =>
        {
            var exits = SEntMan.System<SharedVerbSystem>()
                .GetLocalVerbs(_entryUid, _infectorUid, typeof(AlternativeVerb))
                .Where(verb => verb.Category != null)
                .Select(verb => SEntMan.GetEntity(verb.IconEntity));

            Assert.That(exits.ToArray(), Is.EqualTo(new EntityUid?[] { _otherExitUid, _exitUid }));
        });
    }

    [Test]
    public async Task TravelRechecksNetworkAndWeldsBeforeEmerging()
    {
        await SetUpVents();
        var weldableSystem = SEntMan.System<WeldableSystem>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Vents.TryStartTravel(_infectorUid, _entryUid, _disconnectedUid), Is.False);
            Assert.That(Vents.TryStartTravel(_infectorUid, _entryUid, _exitUid), Is.True);
            Assert.That(IsInfectorAt(_start), Is.True);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitPost(() => weldableSystem.SetWeldedState(_exitUid, true));
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsInfectorAt(_start), Is.True);
            Assert.That(Vents.TryStartTravel(_infectorUid, _entryUid, _exitUid), Is.False);
            weldableSystem.SetWeldedState(_exitUid, false);
            Assert.That(Vents.TryStartTravel(_infectorUid, _entryUid, _exitUid), Is.True);
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Server.WaitAssertion(() => Assert.That(IsInfectorAt(_destination), Is.True));
    }

    [Test]
    public async Task ARefusedRequestKeepsTheExit()
    {
        await SetUpVents();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Vents.TryStartTravel(_infectorUid, _entryUid, _exitUid), Is.True);
            Assert.That(Vents.TryStartTravel(_infectorUid, _entryUid, _otherExitUid), Is.False,
                "a second crawl started during the first");
        });

        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsInfectorAt(_destination), Is.True, "the refused request changed where the infector came out");
            Assert.That(IsInfectorAt(_start), Is.False);
        });
    }

    [Test]
    public async Task BystandersAreNotSentTheExit()
    {
        await SetUpVents();
        await Server.WaitAssertion(() =>
        {
            var humanUid = SSpawnAtPosition(Human, _start);
            Server.PlayerMan.SetAttachedEntity(ServerSession, humanUid);
            Assert.That(Vents.TryStartTravel(_infectorUid, _entryUid, _exitUid), Is.True);
        });
        await Pair.RunTicksSync(10);

        var exitNetEntity = SEntMan.GetNetEntity(_exitUid);
        var infectorNetEntity = SEntMan.GetNetEntity(_infectorUid);
        await Client.WaitAssertion(() =>
        {
            var doAfterComponent = CEntMan.GetComponent<DoAfterComponent>(CEntMan.GetEntity(infectorNetEntity));
            var sentEvent = doAfterComponent.DoAfters.Values.Single().Args.Event;
            Assert.That(sentEvent, Is.TypeOf<KsFloodVentTravelDoAfterEvent>(), "precondition: the bystander is sent the crawl");

            var sentValues = sentEvent.GetType().GetFields().Select(field => field.GetValue(sentEvent));
            Assert.That(sentValues, Has.None.EqualTo(exitNetEntity), "the do-after tells bystanders where the infector comes out");
        });
    }
}
