#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Flood.Carrier;
using Content.Shared._KS14.Flood.Infection;
using Content.Client.Popups;
using Content.Server.Gravity;
using Content.Shared.Effects;
using Content.Shared.Popups;
using Content.Shared.CCVar;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Systems;
using Content.Shared.Gravity;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Client.Timing;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// The attacks of infectors and carriers do something other than hit, and the attacker's client has to know it: an
/// ordinary hit in its place shows damage that the server never dealt.
/// </summary>
public abstract class KsFloodAttackPredictionTest : KsFloodActionTest
{
    protected EntityUid ServerVictim;

    protected async Task SpawnVictim()
    {
        await Server.WaitPost(() =>
        {
            var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
            ServerVictim = SEntMan.SpawnAtPosition("MobHuman", position.Offset(new Vector2(0.4f, 0f)));
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(SPlayer, true);
        });
        await RunTicks(Server.Timing.TickRate);
    }

    /// <summary>
    /// Attacks the victim from the client, and returns the damage that the client predicts.
    /// </summary>
    protected async Task<float> AttackVictim()
    {
        var damage = 0f;
        await Client.WaitAssertion(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            // The test map has no air, which hurts the victim too.
            var before = CEntMan.System<DamageableSystem>().GetTotalDamage(victim);
            Assert.That(CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer).NextAttack, Is.LessThanOrEqualTo(Client.Timing.CurTime));
            CEntMan.RaisePredictiveEvent(new LightAttackEvent(CEntMan.GetNetEntity(victim), CEntMan.GetNetEntity(CPlayer),
                CEntMan.GetNetCoordinates(CEntMan.GetComponent<TransformComponent>(victim).Coordinates)));
            Assert.That(CEntMan.GetComponent<MeleeWeaponComponent>(CPlayer).NextAttack, Is.GreaterThan(Client.Timing.CurTime),
                "The client did not predict the attack at all.");
            damage = (float)CEntMan.System<DamageableSystem>().GetTotalDamage(victim) - (float)before;
        });
        await RunTicks(10);
        return damage;
    }
}

[TestOf(typeof(KsSharedFloodInfectorSystem))]
public sealed class KsFloodLatchPredictionTest : KsFloodAttackPredictionTest
{
    protected override string PlayerPrototype => "KsTestFloodInfector";

    private static readonly ProtoId<SoundCollectionPrototype> LatchSound = "KsFloodLatch";

    [Test]
    public async Task ClientKnowsWhenAnAttackLatches()
    {
        await SpawnVictim();
        Assert.That(await AttackVictim(), Is.Zero, "The client predicted an ordinary hit in place of the latch.");

        TimeSpan nextBite = default;
        await Server.WaitAssertion(() =>
        {
            var component = SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer);
            Assert.That(component.Host, Is.EqualTo(ServerVictim));
            nextBite = component.NextBite;
        });
        await Client.WaitAssertion(() =>
        {
            var component = CEntMan.GetComponent<KsFloodInfectorComponent>(CPlayer);
            Assert.That(component.Host, Is.EqualTo(CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim))));
            Assert.That(component.NextBite, Is.EqualTo(nextBite));
        });
    }

    /// <summary>
    /// The player is attached at once, stays attached while older states are applied, and hears it once.
    /// </summary>
    [Test]
    public async Task LatchIsPredictedAndHeardOnce()
    {
        await SpawnVictim();
        await SendAttack();
        await AssertAttached(true);

        var statesBeforeTheAnswer = 0;
        var clientTiming = Client.ResolveDependency<IClientGameTiming>();
        var lastState = clientTiming.LastRealTick;
        var heard = new HashSet<(EntityUid, string?)>();
        for (var i = 0; i < 20; i++)
        {
            await RunTicks(1);
            await AssertAttached(true);
            await Client.WaitPost(() => CollectLatchSounds(heard));

            if (SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host == null && clientTiming.LastRealTick > lastState)
                statesBeforeTheAnswer++;
            lastState = clientTiming.LastRealTick;
        }

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host, Is.EqualTo(ServerVictim)));
        Assert.That(statesBeforeTheAnswer, Is.Positive, "No older state was applied, so nothing was predicted again.");
        var latchSounds = ProtoMan.Index(LatchSound).PickFiles.Select(path => path.ToString());
        Assert.That(heard, Has.Count.EqualTo(1), "The latch has to be heard once.");
        Assert.That(latchSounds, Does.Contain(heard.Single().Item2));
    }

    /// <summary>
    /// The attacker is shown the latch at once, and only once.
    /// </summary>
    [Test]
    public async Task LatchIsShownWithoutWaiting()
    {
        await SpawnVictim();
        await AssertShown(false, "Something was shown before the latch.");
        await SendAttack();
        await AssertShown(true, "The client did not show its own latch.");

        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var labels = CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Type == PopupType.MediumCaution);
            Assert.That(labels.Select(label => label.Repeats), Is.EqualTo(new[] { 1 }), "The popup was not shown once.");
        });
    }

    /// <summary>
    /// A latch that the server refuses is taken back whole.
    /// </summary>
    [Test]
    public async Task RefusedLatchIsUndone()
    {
        await SpawnVictim();
        await SendAttack();
        await AssertAttached(true);
        await Server.WaitPost(() => SEntMan.EnsureComponent<KsFloodHostComponent>(ServerVictim));

        await RunTicks(20);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<KsFloodInfectorComponent>(SPlayer).Host, Is.Null));
        await AssertAttached(false);
        await Client.WaitAssertion(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            Assert.That(CEntMan.TryGetComponent<KsFloodHostComponent>(victim, out var hostComponent) &&
                        hostComponent.Infector == CPlayer, Is.False);
        });
    }

    /// <summary>
    /// The same as for an autonomous infector: with mob pushing on, neither the player nor the host slides on.
    /// </summary>
    [Test]
    public async Task PlayerInfectorAndMovingHostComeToRest()
    {
        // The pool puts it back.
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.MovementMobPushing, true));
        await RunTicks(5);
        await Server.WaitPost(() =>
        {
            var gridUid = SEntMan.GetComponent<TransformComponent>(SPlayer).GridUid!.Value;
            var maps = SEntMan.System<SharedMapSystem>();
            var grid = SEntMan.GetComponent<MapGridComponent>(gridUid);
            var origin = maps.TileIndicesFor(gridUid, grid, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            var tile = maps.GetTileRef(gridUid, grid, origin).Tile;
            for (var x = -20; x < 40; x++)
            for (var y = -10; y < 10; y++)
                maps.SetTile(gridUid, grid, origin + new Vector2i(x, y), tile);

            SEntMan.System<GravitySystem>().EnableGravity(gridUid, SEntMan.EnsureComponent<GravityComponent>(gridUid));
        });
        await SpawnVictim();
        await Server.WaitPost(() => SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(ServerVictim, new Vector2(2f, 0f)));
        await SendAttack();
        await AssertAttached(true);

        await RunTicks(Server.Timing.TickRate * 3);
        var rest = Vector2.Zero;
        await Server.WaitPost(() => rest = SEntMan.GetComponent<TransformComponent>(ServerVictim).LocalPosition);
        await RunTicks(Server.Timing.TickRate * 2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Vector2.Distance(SEntMan.GetComponent<TransformComponent>(ServerVictim).LocalPosition, rest),
                Is.LessThan(0.05f), "The host slid on.");
            KsFloodLatchMovementTest.AssertPinned(SEntMan, SPlayer, ServerVictim);
        });
        await Client.WaitAssertion(() =>
            KsFloodLatchMovementTest.AssertPinned(CEntMan, CPlayer, CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim))));
    }

    private async Task SendAttack()
    {
        await Client.WaitPost(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            // Something else predicted on the victim makes the client reset it before the infector.
            CEntMan.System<SharedCombatModeSystem>().SetInCombatMode(victim, true);
            CEntMan.RaisePredictiveEvent(new LightAttackEvent(CEntMan.GetNetEntity(victim), CEntMan.GetNetEntity(CPlayer),
                CEntMan.GetNetCoordinates(CEntMan.GetComponent<TransformComponent>(victim).Coordinates)));
        });
    }

    private async Task AssertShown(bool shown, string message)
    {
        await Client.WaitAssertion(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(CEntMan.System<PopupSystem>().WorldLabels.Any(label => label.Type == PopupType.MediumCaution),
                    Is.EqualTo(shown), message);
                Assert.That(CEntMan.HasComponent<ColorFlashEffectComponent>(victim), Is.EqualTo(shown), message);
            }
        });
    }

    private async Task AssertAttached(bool attached)
    {
        await Client.WaitAssertion(() =>
        {
            var victim = CEntMan.GetEntity(SEntMan.GetNetEntity(ServerVictim));
            using (Assert.EnterMultipleScope())
            {
                Assert.That(CEntMan.GetComponent<KsFloodInfectorComponent>(CPlayer).Host == victim, Is.EqualTo(attached),
                    "The client has the wrong host.");
                Assert.That(CEntMan.System<KsFloodLatchSystem>().IsLatchedTo(CPlayer, victim), Is.EqualTo(attached),
                    "The client has the wrong latch.");
                Assert.That(CEntMan.GetComponent<TransformComponent>(CPlayer).ParentUid == victim, Is.EqualTo(attached),
                    "The client has the infector in the wrong place.");
            }
        });
    }

    /// <summary>
    /// Adds the latching sounds that the player can hear now.
    /// </summary>
    private void CollectLatchSounds(HashSet<(EntityUid, string?)> heard)
    {
        var latchSounds = Client.ResolveDependency<IPrototypeManager>().Index(LatchSound).PickFiles.Select(path => path.ToString()).ToHashSet();
        var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audioComponent))
        {
            if (latchSounds.Contains(audioComponent.FileName))
                heard.Add((uid, audioComponent.FileName));
        }
    }
}

[TestOf(typeof(KsSharedFloodCarrierSystem))]
public sealed class KsFloodRupturePredictionTest : KsFloodAttackPredictionTest
{
    protected override string PlayerPrototype => "KsTestFloodCarrier";

    [Test]
    public async Task ClientKnowsThatAnAttackRuptures()
    {
        await SpawnVictim();
        Assert.That(await AttackVictim(), Is.Zero, "The client predicted an ordinary hit in place of the rupture.");
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(SPlayer), Is.False));
    }
}
