#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Someone an NPC only fought back at, out of its sight when it lets that go, is not hunted on. Controls: a real hostile,
///         as lost, and someone it only knows of from a squadmate, whose foe that is.
/// </summary>
[TestFixture]
[TestOf(typeof(NpcPerceptionSystem))]
public sealed class KsNpcFormerFoeTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task AFoeNoLongerIsForgottenOutOfSight()
    {
        var map = await Pair.CreateTestMap();
        var perceptionSystem = SEntMan.System<NpcPerceptionSystem>();
        EntityUid observer = default, former = default, foe = default, toldOf = default;

        await Server.WaitAssertion(() =>
        {
            var gridUid = MakeGrid(SEntMan, Server.ResolveDependency<ITileDefinitionManager>(), map.MapId, map.Grid, new(-5, -5), new(10, 5)).Owner;
            observer = SpawnAt(SEntMan, LonerMob, gridUid, 0, 0);
            SEntMan.System<NPCSystem>().SleepNPC(observer);
            former = SpawnAt(SEntMan, SyndicateMob, gridUid, 3, 0); // its own faction, so no foe but by what it did
            foe = SpawnAt(SEntMan, NanoTrasenMob, gridUid, 3, 2);
            var away = new EntityCoordinates(gridUid, new Vector2(0.5f, 60.5f));
            toldOf = SEntMan.SpawnEntity(SyndicateMob, away);

            var factionSystem = SEntMan.System<NpcFactionSystem>();
            factionSystem.AggroEntity(observer, former);
            perceptionSystem.UpdateNow(observer);

            var transformSystem = SEntMan.System<SharedTransformSystem>();
            transformSystem.SetCoordinates(former, away);
            transformSystem.SetCoordinates(foe, away);
            perceptionSystem.UpdateNow(observer);
            foreach (var uid in new[] { former, foe })
            {
                Assert.That(perceptionSystem.TryGetContact(observer, uid, out var lost) && lost.State == NpcContactState.Lost, "precondition: both are lost");
            }

            perceptionSystem.SetContact(observer, toldOf, new NpcContact(NpcContactState.Reported,
                FirstSeen: SGameTiming.CurTime,
                LastSeen: SGameTiming.CurTime,
                LastConspicuous: default,
                away,
                LastKnownVelocity: default,
                ContainerUid: null,
                Reacted: false));
            factionSystem.DeAggroEntity(observer, former);
            perceptionSystem.UpdateNow(observer);

            using var scope = Assert.EnterMultipleScope();
            Assert.That(perceptionSystem.TryGetContact(observer, former, out _), Is.False, "someone it has nothing against any more is still looked for");
            Assert.That(perceptionSystem.TryGetContact(observer, foe, out _), "a real hostile was forgotten");
            Assert.That(perceptionSystem.TryGetContact(observer, toldOf, out _), "a squadmate's foe was forgotten");
        });
    }
}
