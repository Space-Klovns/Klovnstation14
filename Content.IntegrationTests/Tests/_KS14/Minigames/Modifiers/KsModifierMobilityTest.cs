#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server._KS14.Minigames.Modifiers;
using Content.Server._KS14.Minigames.Modifiers.Effects;
using Content.Server.Explosion.EntitySystems;
using Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.Minigames.Modifiers.Effects;
using Content.Server.Storage.EntitySystems;
using Content.Shared.Buckle.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Traits.Assorted;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Ranged.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Modifiers;

/// <summary>The modifiers that move bodies or change how they handle, through a real match.</summary>
[TestFixture]
[TestOf(typeof(KsModifierMobilitySystem))]
public sealed class KsModifierMobilityTest : KsDeathmatchModifierTestBase
{
    [Test]
    public async Task TeleportsMove()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (Teleports, 1f));
        var clone = CloneOf(fighters[0]);

        var before = default(System.Numerics.Vector2);
        await Server.WaitPost(() => before = SEntMan.GetComponent<TransformComponent>(clone).Coordinates.Position);

        // The tile is picked at random, and can be the one the clone is on already: as many teleports as it takes.
        var moved = false;
        for (var second = 0; second < 20 && !moved; second++)
        {
            await RunSeconds(1f);
            await Server.WaitPost(() => moved = SEntMan.GetComponent<TransformComponent>(clone).Coordinates.Position != before);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(LobbyOf(match).Phase, Is.Not.EqualTo(KsMinigamePhase.Ending), "the match is still running");
            var transform = SEntMan.GetComponent<TransformComponent>(clone);
            Assert.That(transform.MapUid, Is.EqualTo(match.Comp.Arena), "the clone is still in the arena");
            Assert.That(moved, "the clone has been teleported");
            Assert.That(IsOnTileCentre(clone), Is.True, "the clone lands on a tile's centre, not on the corner of four");
        });
    }

    [Test]
    public async Task ForcefieldTrailSpawnsBehind()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (Trail, 3f));
        var clone = CloneOf(fighters[0]);

        Vector2i oldTile = default;
        await Server.WaitPost(() =>
        {
            var transform = SEntMan.GetComponent<TransformComponent>(clone);
            var grid = transform.GridUid!.Value;
            var gridComp = SEntMan.GetComponent<MapGridComponent>(grid);
            oldTile = SEntMan.System<SharedMapSystem>().LocalToTile(grid, gridComp, transform.Coordinates);

            // Move one tile east.
            var destination = SEntMan.System<SharedMapSystem>().ToCoordinates(grid, oldTile + new Vector2i(1, 0), gridComp);
            SEntMan.System<SharedTransformSystem>().SetCoordinates(clone, destination);
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var arena = match.Comp.Arena!.Value;
            var mines = PrototypeEntities(arena, Forcefield);
            Assert.That(mines.Any(forcefield => TileOf(forcefield) == oldTile), Is.True,
                "a forcefield sits on the tile the clone left");
        });
    }

    [Test]
    public async Task AimScalesHeldGunSpread()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);

        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null, "the lobby is created");
            Assert.That(Lobbies.Join(fighters[1].Session, lobby.Comp.Id), Is.Null, "the player joins");
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, Arena), Is.Null, "the arena is chosen");
            Assert.That(Lobbies.SetModifier(host, Aim, true, 0.5f), Is.Null, "the aim modifier is chosen");
            Assert.That(Lobbies.CanStart(lobby), Is.Null, "the lobby can start");
            Lobbies.BeginGame(lobby);
        });
        await Pair.RunTicksSync(3);

        await Server.WaitPost(() =>
        {
            var clone = CloneOf(fighters[0]);
            var gun = SEntMan.SpawnAtPosition("WeaponPistolMk58", SEntMan.GetComponent<TransformComponent>(clone).Coordinates);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(clone, gun), Is.True, "the gun goes into a hand");
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var clone = CloneOf(fighters[0]);
            var hands = SEntMan.System<SharedHandsSystem>();
            EntityUid? gun = null;
            foreach (var held in hands.EnumerateHeld(clone))
            {
                if (SEntMan.HasComponent<GunComponent>(held))
                    gun = held;
            }

            Assert.That(gun, Is.Not.Null, "the clone holds a gun");
            var aimed = SEntMan.GetComponent<KsModifierAimedGunComponent>(gun!.Value);
            Assert.That(aimed.Value, Is.EqualTo(0.5f), "the held gun carries the aim multiplier");
        });
    }

    [Test]
    public async Task ParaplegicTeleportsWithWheelchair()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (Paraplegic, 1f), (Teleports, 1f));
        var clone = CloneOf(fighters[0]);

        EntityUid chair = default;
        var before = default(MapCoordinates);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<LegsParalyzedComponent>(clone), Is.True, "the legs are paralyzed");
            var buckle = SEntMan.GetComponent<BuckleComponent>(clone);
            Assert.That(buckle.BuckledTo, Is.Not.Null, "the body starts in a wheelchair");
            chair = buckle.BuckledTo!.Value;
            before = SEntMan.System<SharedTransformSystem>().GetMapCoordinates(chair);
        });

        // The tile is picked at random, and can be the one the chair is on already: as many teleports as it takes.
        var moved = false;
        for (var second = 0; second < 20 && !moved; second++)
        {
            await RunSeconds(1f);
            await Server.WaitPost(() => moved = SEntMan.System<SharedTransformSystem>().GetMapCoordinates(chair) != before);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<BuckleComponent>(clone).BuckledTo, Is.EqualTo(chair), "the body is still in its chair");
            Assert.That(moved, "the chair is teleported with the body in it");
        });
    }

    [Test]
    public async Task TeleportsLeaveAContainedBody()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (Teleports, 1f));
        var clone = CloneOf(fighters[0]);

        EntityUid locker = default;
        await Server.WaitPost(() =>
        {
            locker = SEntMan.SpawnAtPosition(Locker, SEntMan.GetComponent<TransformComponent>(clone).Coordinates);
            Assert.That(SEntMan.System<EntityStorageSystem>().Insert(clone, locker), Is.True, "the clone is shut in a locker");
        });

        await RunSeconds(2.5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(clone).ParentUid, Is.EqualTo(locker),
                "a body inside a container is not pulled out from under it");
            var teleport = SEntMan.GetComponent<KsModifierTeleportsComponent>(clone);
            // Between ticks the clock already reads the next tick's time, so a teleport due on that tick is not late:
            //      what counts is that it is after the last tick that ran, not stuck at a time already gone by.
            var timing = Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>();
            Assert.That(teleport.NextTeleport, Is.GreaterThan(timing.CurTime - timing.TickPeriod),
                "a skipped teleport is rescheduled, not retried every tick");
        });
    }

    /// <summary>
    ///     A pull is a joint with no length it breaks at: kept through a teleport, it would yank the two back together
    ///         across the arena.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TeleportingBreaksAPull(bool pullerTeleports)
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (Teleports, 1f));
        var pullerUid = CloneOf(fighters[0]);
        var pulledUid = CloneOf(fighters[1]);

        await Server.WaitPost(() => SEntMan.RemoveComponent<KsModifierTeleportsComponent>(pullerTeleports ? pulledUid : pullerUid));
        await StartPull(pullerUid, pulledUid);
        await RunUntilTeleported(pullerTeleports ? pullerUid : pulledUid);

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<PullableComponent>(pulledUid).Puller, Is.Null));
    }

    [Test]
    public async Task TeleportingBreaksAPullOnTheWheelchair()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (Paraplegic, 1f), (Teleports, 1f));
        var clone = CloneOf(fighters[0]);

        EntityUid chair = default;
        EntityUid pullerUid = default;
        await Server.WaitPost(() =>
        {
            chair = SEntMan.GetComponent<BuckleComponent>(clone).BuckledTo!.Value;
            pullerUid = SEntMan.SpawnAtPosition(Human, SEntMan.GetComponent<TransformComponent>(chair).Coordinates);
        });
        await StartPull(pullerUid, chair);
        await RunUntilTeleported(clone);

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<PullableComponent>(chair).Puller, Is.Null));
    }

    private async Task StartPull(EntityUid pullerUid, EntityUid pulledUid)
    {
        await Server.WaitAssertion(() =>
        {
            var coordinates = SEntMan.GetComponent<TransformComponent>(pulledUid).Coordinates;
            SEntMan.System<SharedTransformSystem>().SetCoordinates(pullerUid, coordinates.Offset(new System.Numerics.Vector2(0.5f, 0f)));
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(pullerUid, pulledUid), Is.True, "precondition: the pull starts");
        });
    }

    /// <summary>Runs until the body's next teleport is a later one, i.e. until it has just teleported.</summary>
    private async Task RunUntilTeleported(EntityUid uid)
    {
        TimeSpan due = default;
        await Server.WaitPost(() => due = SEntMan.GetComponent<KsModifierTeleportsComponent>(uid).NextTeleport);
        for (var tick = 0; tick < 300; tick++)
        {
            await Pair.RunTicksSync(1);
            var teleported = false;
            await Server.WaitPost(() => teleported = SEntMan.GetComponent<KsModifierTeleportsComponent>(uid).NextTeleport != due);
            if (teleported)
                return;
        }

        Assert.Fail("the body never teleported");
    }

    private static readonly EntProtoId Human = "MobHuman";
    private readonly EntProtoId Locker = "LockerSteel";
}
