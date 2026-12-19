using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Bed.Sleep;
using Content.Shared.CCVar;
using NUnit.Framework;
using Robust.Shared;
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
