#nullable enable
using System.Numerics;
using Content.Client._KS14.Flood.Infection;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Standing;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using ServerInfectorSystem = Content.Server._KS14.Flood.Infection.KsFloodInfectorSystem;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// An onlooker sees a latched infector on top of its host, whatever the host does and whenever they come to see it.
/// </summary>
[TestOf(typeof(KsFloodLatchedDepthSystem))]
public sealed class KsFloodLatchedDepthTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private readonly EntProtoId _hostPrototype = "MobHuman";
    private readonly EntProtoId _infectorPrototype = "KsTestFloodInfector";

    private EntityUid _hostUid;
    private EntityUid _infectorUid;

    private async Task Spawn(Vector2 offset)
    {
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.GetCoordinates(PlayerCoords).Offset(offset);
            _hostUid = SEntMan.SpawnAtPosition(_hostPrototype, coordinates);
            _infectorUid = SEntMan.SpawnAtPosition(_infectorPrototype, coordinates);
            SEntMan.RemoveComponent<HTNComponent>(_infectorUid);
        });
        await RunTicks(5);
    }

    private async Task Latch()
    {
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<ServerInfectorSystem>().TryLatch(
            (_infectorUid, SEntMan.GetComponent<KsFloodInfectorComponent>(_infectorUid)), _hostUid), Is.True));
        await RunTicks(5);
    }

    private int Depth(EntityUid serverUid)
        => CEntMan.GetComponent<SpriteComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(serverUid))).DrawDepth;

    private async Task AssertAbove(string when)
        => await Client.WaitAssertion(() => Assert.That(Depth(_infectorUid), Is.GreaterThan(Depth(_hostUid)),
            $"The infector is not drawn above its host {when}."));

    [Test]
    public async Task DrawnAboveTheHostUntilItLetsGo()
    {
        await Spawn(Vector2.Zero);
        var depthBefore = 0;
        await Client.WaitPost(() => depthBefore = Depth(_infectorUid));

        await Latch();
        await AssertAbove("once latched");
        foreach (var direction in new[] { Direction.North, Direction.East, Direction.South, Direction.West })
        {
            await Server.WaitPost(() => Transform.SetLocalRotation(_hostUid, direction.ToAngle()));
            await RunTicks(3);
            await AssertAbove($"facing {direction}");
        }

        await Server.WaitPost(() => SEntMan.System<StandingStateSystem>().Down(_hostUid));
        await RunTicks(5);
        await AssertAbove("lying down");
        await Server.WaitPost(() => SEntMan.System<StandingStateSystem>().Stand(_hostUid, force: true));
        await RunTicks(5);
        await AssertAbove("standing up again");

        await Server.WaitPost(() => SEntMan.System<KsFloodLatchSystem>().Detach(_infectorUid));
        await RunTicks(5);
        await Client.WaitAssertion(() => Assert.That(Depth(_infectorUid), Is.EqualTo(depthBefore),
            "It kept its raised depth after letting go."));
    }

    [Test]
    public async Task DrawnAboveAHostThatComesIntoView()
    {
        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CVars.NetPVS, true);
            // Far less than how far off the two are spawned.
            Server.CfgMan.SetCVar(CVars.NetMaxUpdateRange, 20f);
        });
        await Spawn(new Vector2(200f, 0f));
        await Latch();
        await Client.WaitAssertion(() => Assert.That(
            CEntMan.TryGetEntity(SEntMan.GetNetEntity(_infectorUid), out _), Is.False, "It was in view all along."));

        for (var i = 0; i < 2; i++)
        {
            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, SEntMan.GetComponent<TransformComponent>(_hostUid).Coordinates));
            await RunTicks(20);
            await AssertAbove(i == 0 ? "on first coming into view" : "on coming back into view");
            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, SEntMan.GetCoordinates(PlayerCoords)));
            await RunTicks(20);
        }
    }
}
