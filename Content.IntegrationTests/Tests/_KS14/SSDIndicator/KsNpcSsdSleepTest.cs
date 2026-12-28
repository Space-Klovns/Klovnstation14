using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Bed.Sleep;
using Content.Shared.CCVar;
using Content.Shared.SSDIndicator;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.SSDIndicator;

/// <summary>
///     With <c>ic.ssd_sleep</c> on, a body no player is attached to falls asleep after the SSD time; an NPC must not, or every
///         NPC lies on the floor asleep and is re-slept every second (the raid footsoldiers' "Deleting an already deleted
///         component ... Stunned" spam).
/// </summary>
public sealed class KsNpcSsdSleepTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    // Upstream's: an HTN NPC human, and a plain human with no AI.
    private static readonly EntProtoId NpcPrototype = "MobSyndicateFootsoldier";
    private static readonly EntProtoId BodyPrototype = "MobHuman";

    [Test]
    public async Task TestNpcDoesNotSsdSleep()
    {
        await OverrideCVar(Side.Server, CCVars.ICSSDSleep, true);
        await OverrideCVar(Side.Server, CCVars.ICSSDSleepTime, 1f);

        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        await Server.WaitPost(() =>
        {
            var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
            gridUid = MakeGrid(Server.EntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(6, 6)).Owner;
            GiveGravity(Server.EntMan, gridUid);
        });

        EntityUid npcUid = default;
        EntityUid bodyUid = default;
        await Server.WaitPost(() =>
        {
            npcUid = Server.EntMan.SpawnAttachedTo(NpcPrototype, new EntityCoordinates(gridUid, new Vector2(0f, 0f)));
            bodyUid = Server.EntMan.SpawnAttachedTo(BodyPrototype, new EntityCoordinates(gridUid, new Vector2(3f, 0f)));
        });

        // Well past the SSD time.
        await Server.WaitRunTicks(Server.Timing.TickRate * 4);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.EntMan.HasComponent<SleepingComponent>(bodyUid),
                "control: a body no player was ever attached to should SSD-sleep, or this test checks nothing");
            Assert.That(Server.EntMan.HasComponent<SleepingComponent>(npcUid), Is.False,
                "an NPC should never SSD-sleep");
        });
    }
}

/// <summary>
///     A client leaves SSD bodies standing with <c>ic.ssd_sleep</c> off. It once ran the sleep itself without being told:
///         the server never set a sleep time, and the client took every SSD body for overdue and knocked it down again
///         every tick.
/// </summary>
public sealed class KsSsdSleepDisabledPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId BodyPrototype = "MobHuman";

    [Test]
    public async Task TestClientDoesNotSleepBodiesWithSsdSleepOff()
    {
        await OverrideCVar(Side.Server, CCVars.ICSSDSleep, true);

        // Turned off the way an admin does it in a running round.
        await Server.WaitPost(() => Server.ResolveDependency<IConsoleHost>().ExecuteCommand($"sudo cvar {CCVars.ICSSDSleep.Name} false"));
        await Pair.RunTicksSync(10);

        var map = await Pair.CreateTestMap();
        EntityUid bodyUid = default;
        await Server.WaitPost(() => bodyUid = Server.EntMan.SpawnAttachedTo(BodyPrototype, map.GridCoords));
        await Pair.RunTicksSync(30);

        // Looked at tick by tick: the client throws its guess away and makes it again with every state it gets.
        var clientBodyUid = Pair.ToClientUid(bodyUid);
        var ticksAsleep = 0;
        var ticksKnockedDown = 0;
        for (var i = 0; i < Server.Timing.TickRate * 2; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                ticksAsleep += Client.EntMan.HasComponent<SleepingComponent>(clientBodyUid) ? 1 : 0;
                ticksKnockedDown += Client.EntMan.HasComponent<KnockedDownComponent>(clientBodyUid) ? 1 : 0;
            });
        }

        await Server.WaitAssertion(() => Assert.That(Server.CfgMan.GetCVar(CCVars.ICSSDSleep), Is.False,
            "the command should turn SSD sleep off on the server"));

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Client.CfgMan.GetCVar(CCVars.ICSSDSleep), Is.False,
                    "the client should be told that the server has SSD sleep off");
                Assert.That(Client.EntMan.GetComponent<SSDIndicatorComponent>(clientBodyUid).IsSSD,
                    "control: the client should see a body no player is attached to as SSD, or this test checks nothing");
                Assert.That(ticksAsleep, Is.Zero,
                    "the client put an SSD body to sleep although the server has SSD sleep off");
                Assert.That(ticksKnockedDown, Is.Zero,
                    "the client knocked an SSD body down although the server has SSD sleep off");
            });
        });
    }

    /// <summary>The client sets the sleep time too as its player leaves a body, so it needs the server's wait.</summary>
    [Test]
    public async Task TestClientIsToldHowLongSsdSleepTakes()
    {
        await OverrideCVar(Side.Server, CCVars.ICSSDSleepTime, 3600f);
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() => Assert.That(Client.CfgMan.GetCVar(CCVars.ICSSDSleepTime), Is.EqualTo(3600f)));
    }
}
