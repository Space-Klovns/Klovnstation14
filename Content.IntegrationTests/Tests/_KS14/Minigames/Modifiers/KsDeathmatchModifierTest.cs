#nullable enable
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
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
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

/// <summary>
///     Modifiers through a real deathmatch: the components reach every clone and the arena, and the effects fire.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMinigameModifierSystem))]
public sealed class KsDeathmatchModifierTest : KsDeathmatchTestBase
{
    [TestPrototypes]
    private const string ModifierPrototypes = @"
- type: ksMinigameModifier
  id: KsTestDmSpeed
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 0
  slider:
    min: 0.5
    max: 2
    step: 0.1
    default: 1.5
    format: ks-minigame-modifier-format-multiplier
  playerComponents:
  - type: KsModifierSpeed

- type: ksMinigameModifier
  id: KsTestDmMinefield
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 1
  slider:
    min: 1
    max: 100
    step: 1
    default: 100
    format: ks-minigame-modifier-format-percent
  arenaComponents:
  - type: KsModifierMinefield

- type: ksMinigameModifier
  id: KsTestDmHealth
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 2
  slider:
    min: 0.25
    max: 4
    step: 0.25
    default: 2
    format: ks-minigame-modifier-format-multiplier
  playerComponents:
  - type: KsModifierHealth

- type: ksMinigameModifier
  id: KsTestDmTenacity
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 3
  playerComponents:
  - type: KsModifierTenacity

- type: ksMinigameModifier
  id: KsTestDmNoKnockdown
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 4
  playerComponents:
  - type: KsModifierNoKnockdown

- type: ksMinigameModifier
  id: KsTestDmExplosiveDeath
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 5
  playerComponents:
  - type: KsModifierExplosiveDeath

- type: ksMinigameModifier
  id: KsTestDmTeleports
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 6
  slider:
    min: 1
    max: 5
    step: 1
    default: 1
    format: ks-minigame-modifier-format-seconds
  playerComponents:
  - type: KsModifierTeleports

- type: ksMinigameModifier
  id: KsTestDmTrail
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 7
  slider:
    min: 1
    max: 10
    step: 0.5
    default: 3
    format: ks-minigame-modifier-format-seconds
  playerComponents:
  - type: KsModifierForcefieldTrail

- type: ksMinigameModifier
  id: KsTestDmAim
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 8
  slider:
    min: 0
    max: 3
    step: 0.05
    default: 0.5
    format: ks-minigame-modifier-format-multiplier
  playerComponents:
  - type: KsModifierAim

- type: entity
  id: KsTestDmThresholdMob
  components:
  - type: MindContainer
  - type: MobState
  - type: MobThresholds
    thresholds:
      100: Critical
      200: Dead
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: SlowOnDamage
    speedModifierThresholds:
      100: 0.5

- type: entity
  id: KsTestDmDamageableMob
  components:
  - type: MindContainer
  - type: MobState
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
";

    private readonly ProtoId<KsMinigameModifierPrototype> Speed = "KsTestDmSpeed";
    private readonly ProtoId<KsMinigameModifierPrototype> Minefield = "KsTestDmMinefield";
    private readonly ProtoId<KsMinigameModifierPrototype> Health = "KsTestDmHealth";
    private readonly ProtoId<KsMinigameModifierPrototype> Tenacity = "KsTestDmTenacity";
    private readonly ProtoId<KsMinigameModifierPrototype> NoKnockdown = "KsTestDmNoKnockdown";
    private readonly ProtoId<KsMinigameModifierPrototype> ExplosiveDeath = "KsTestDmExplosiveDeath";
    private readonly ProtoId<KsMinigameModifierPrototype> Teleports = "KsTestDmTeleports";
    private readonly ProtoId<KsMinigameModifierPrototype> Trail = "KsTestDmTrail";
    private readonly ProtoId<KsMinigameModifierPrototype> Aim = "KsTestDmAim";
    private readonly EntProtoId ThresholdMob = "KsTestDmThresholdMob";
    private readonly EntProtoId DamageableMob = "KsTestDmDamageableMob";

    private KsMinigameModifierSystem Modifiers => SEntMan.System<KsMinigameModifierSystem>();
    private KsMinigameOptionsSystem Options => SEntMan.System<KsMinigameOptionsSystem>();

    private async Task<T> OnServer<T>(System.Func<T> action)
    {
        T result = default!;
        await Server.WaitPost(() => result = action());
        return result;
    }

    /// <summary>A match whose host has already picked the given modifiers (id to slider value).</summary>
    private async Task<Entity<KsDeathmatchComponent>> StartMatchWith(
        List<KsDeathmatchTestBase.Fighter> fighters,
        params (ProtoId<KsMinigameModifierPrototype> Id, float Value)[] modifiers)
    {
        Entity<KsDeathmatchComponent> match = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null, "the lobby is created");
            foreach (var fighter in fighters.Skip(1))
                Assert.That(Lobbies.Join(fighter.Session, lobby.Comp.Id), Is.Null, "the player joins");

            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, Arena), Is.Null, "the arena is chosen");
            foreach (var (id, value) in modifiers)
                Assert.That(Lobbies.SetModifier(host, id, true, value), Is.Null, $"the modifier {id} is chosen");

            Assert.That(Lobbies.CanStart(lobby), Is.Null, "the lobby can start");
            Lobbies.BeginGame(lobby);
            match = (lobby.Owner, SEntMan.GetComponent<KsDeathmatchComponent>(lobby));
        });
        await Pair.RunTicksSync(3);
        return match;
    }

    [Test]
    public async Task PlayerComponentsReachEveryClone()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (Speed, 1.5f));

        await Server.WaitAssertion(() =>
        {
            foreach (var fighter in fighters)
            {
                var clone = CloneOf(fighter);
                Assert.That(SEntMan.HasComponent<KsModifierSpeedComponent>(clone), Is.True, "the speed component reaches the clone");
                var movement = SEntMan.GetComponent<MovementSpeedModifierComponent>(clone);
                Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(movement.BaseSprintSpeed * 1.5f).Within(0.001f),
                    "the sprint speed is the base scaled by 1.5");
            }
        });
    }

    [Test]
    public async Task ArenaComponentsReachArena()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (Minefield, 100f));
        var arena = match.Comp.Arena!.Value;

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsModifierMinefieldComponent>(arena), Is.True, "the minefield component reaches the arena");

            var mines = PrototypeEntities(arena, "KsMinigameLandMine");
            Assert.That(mines.Count, Is.GreaterThan(0), "a 100% minefield lays mines");

            var spawnTiles = SpawnTiles(arena);
            foreach (var mine in mines)
            {
                var tile = TileOf(mine);
                Assert.That(IsNearSpawn(tile, spawnTiles), Is.False, "no mine sits within one tile of a spawn point");
            }
        });
    }

    [Test]
    public async Task HealthMultipliesThresholds()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(1, map);

        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, Arena), Is.Null);
            Assert.That(Lobbies.SetModifier(host, Health, true, 2f), Is.Null);

            body = SEntMan.SpawnAtPosition(ThresholdMob, map.GridCoords);
            Modifiers.ApplyToPlayer(lobby, body);
        });

        await Server.WaitAssertion(() =>
        {
            var thresholds = SEntMan.GetComponent<MobThresholdsComponent>(body);
            Assert.That(thresholds.Thresholds[FixedPoint2.New(200)], Is.EqualTo(MobState.Critical),
                "the old Dead threshold now reads Critical");
            Assert.That(thresholds.Thresholds[FixedPoint2.New(400)], Is.EqualTo(MobState.Dead),
                "the Dead threshold is doubled");
        });
    }

    [Test]
    public async Task TenacityNoCrit()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(1, map);

        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, Arena), Is.Null);
            Assert.That(Lobbies.SetModifier(host, Tenacity, true, 1f), Is.Null);

            body = SEntMan.SpawnAtPosition(ThresholdMob, map.GridCoords);
            Modifiers.ApplyToPlayer(lobby, body);
        });

        await Server.WaitAssertion(() =>
        {
            var thresholds = SEntMan.GetComponent<MobThresholdsComponent>(body);
            Assert.That(thresholds.Thresholds[FixedPoint2.New(200)], Is.EqualTo(MobState.Dead),
                "the Critical threshold is set to the Dead threshold");
            Assert.That(SEntMan.HasComponent<SlowOnDamageComponent>(body), Is.False, "the pain slowdown is removed");
        });
    }

    [Test]
    public async Task NoKnockdownBlocksStun()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (NoKnockdown, 1f));

        await Server.WaitAssertion(() =>
        {
            var stun = SEntMan.System<SharedStunSystem>();
            Assert.That(stun.TryUpdateStunDuration(CloneOf(fighters[0]), TimeSpan.FromSeconds(2)), Is.False,
                "the stun is refused");
        });
    }

    [Test]
    public async Task ExplosiveDeathExplodes()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatchWith(fighters, (ExplosiveDeath, 1f));

        var clone = CloneOf(fighters[0]);
        EntityUid neighbor = default;
        await Server.WaitPost(() =>
        {
            var coordinates = SEntMan.GetComponent<TransformComponent>(clone).Coordinates.Offset(new System.Numerics.Vector2(1f, 0f));
            neighbor = SEntMan.SpawnAtPosition(DamageableMob, coordinates);
        });

        await Kill(clone);
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            var damage = SEntMan.System<DamageableSystem>().GetTotalDamage(neighbor);
            Assert.That(damage, Is.GreaterThan(FixedPoint2.Zero), "the death explosion damages a neighbour");
        });
    }

    [Test]
    public async Task TeleportsMove()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters, (Teleports, 1f));
        var clone = CloneOf(fighters[0]);

        var before = default(System.Numerics.Vector2);
        await Server.WaitPost(() => before = SEntMan.GetComponent<TransformComponent>(clone).Coordinates.Position);
        await RunSeconds(2.5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LobbyOf(match).Phase, Is.Not.EqualTo(KsMinigamePhase.Ending), "the match is still running");
            var transform = SEntMan.GetComponent<TransformComponent>(clone);
            Assert.That(transform.MapUid, Is.EqualTo(match.Comp.Arena), "the clone is still in the arena");
            Assert.That(transform.Coordinates.Position, Is.Not.EqualTo(before), "the clone has been teleported");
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
            var mines = PrototypeEntities(arena, "KsMinigameForcefield");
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
    public async Task AnyLoadoutOffersEveryLoadout()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);

        EntityUid lobbyUid = default;
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.Join(fighters[1].Session, lobby.Comp.Id), Is.Null);
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, QuickArena), Is.Null);
            lobbyUid = lobby.Owner;
        });

        var all = await OnServer(() => SProtoMan.EnumeratePrototypes<KsDeathmatchLoadoutPrototype>().Select(loadout => loadout.ID).OrderBy(id => id).ToHashSet());
        var without = await OnServer(() => LoadoutChoices(lobbyUid));
        Assert.That(without, Is.Not.EqualTo(all), "the arena does not offer every loadout by default");

        await Server.WaitPost(() =>
        {
            var lobby = (lobbyUid, SEntMan.GetComponent<KsMinigameLobbyComponent>(lobbyUid));
            Assert.That(Modifiers.SetModifier(lobby, AnyLoadout, true, 1f), Is.Null);
        });

        var with = await OnServer(() => LoadoutChoices(lobbyUid));
        Assert.That(with, Is.EqualTo(all), "Any Loadout offers every loadout");
    }

    [Test]
    public async Task ProtectedArenaStopsExplosions()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatchWith(fighters);
        var arena = match.Comp.Arena!.Value;

        // Protected arena is on by default: lock the grid and explode a shell in it, then the tiles must be untouched.
        var before = await OnServer(() => FloorTileTypeIds(arena));
        Assert.That(before.Count, Is.GreaterThan(0), "the arena has floor tiles");

        await Server.WaitPost(() =>
        {
            var tiles = SEntMan.System<KsModifierArenaTilesSystem>();
            Assert.That(tiles.TryPickFreeTile(arena, out var coordinates), Is.True, "there is a free tile to shell");
            var explosion = SEntMan.System<ExplosionSystem>();
            explosion.QueueExplosion(SEntMan.System<SharedTransformSystem>().ToMapCoordinates(coordinates),
                "MicroBomb", 120f, 5f, 30f, null);
        });
        await Pair.RunTicksSync(20);

        await Server.WaitAssertion(() =>
        {
            Assert.That(FloorTileTypeIds(arena), Is.EqualTo(before), "a protected arena breaks no tile");
        });
    }

    private HashSet<string> LoadoutChoices(EntityUid lobbyUid)
    {
        var lobby = (lobbyUid, SEntMan.GetComponent<KsMinigameLobbyComponent>(lobbyUid));
        var options = Options.GetOptions(lobby);
        var loadout = options.Find(option => option.Id == KsDeathmatchSystem.LoadoutOption)!;
        return loadout.Choices.Select(choice => choice.Value).OrderBy(value => value).ToHashSet();
    }

    /// <summary>Every floor tile's indices and type id, sorted, so an explosion that breaks a tile changes the snapshot.</summary>
    private List<string> FloorTileTypeIds(EntityUid arena)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var tiles = new List<string>();
        var query = SEntMan.EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (query.MoveNext(out var gridUid, out var gridComp, out var transform))
        {
            if (transform.MapUid != arena)
                continue;

            foreach (var tile in mapSystem.GetAllTiles(gridUid, gridComp))
                tiles.Add($"{tile.GridIndices.X},{tile.GridIndices.Y}:{tile.Tile.TypeId}");
        }

        tiles.Sort();
        return tiles;
    }

    private List<EntityUid> PrototypeEntities(EntityUid map, string prototype)
    {
        var entities = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metadata, out var transform))
        {
            if (transform.MapUid == map && metadata.EntityPrototype?.ID == prototype)
                entities.Add(uid);
        }

        return entities;
    }

    private HashSet<Vector2i> SpawnTiles(EntityUid arena)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var tiles = new HashSet<Vector2i>();
        var query = SEntMan.EntityQueryEnumerator<KsDeathmatchSpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out _, out var transform))
        {
            if (transform.MapUid == arena && transform.GridUid is { } grid && SEntMan.TryGetComponent<MapGridComponent>(grid, out var gridComp))
                tiles.Add(mapSystem.LocalToTile(grid, gridComp, transform.Coordinates));
        }

        return tiles;
    }

    private Vector2i TileOf(EntityUid uid)
    {
        var transform = SEntMan.GetComponent<TransformComponent>(uid);
        var grid = transform.GridUid!.Value;
        var gridComp = SEntMan.GetComponent<MapGridComponent>(grid);
        return SEntMan.System<SharedMapSystem>().LocalToTile(grid, gridComp, transform.Coordinates);
    }

    private static bool IsNearSpawn(Vector2i tile, HashSet<Vector2i> spawnTiles)
    {
        foreach (var spawn in spawnTiles)
        {
            if (System.Math.Abs(tile.X - spawn.X) <= 1 && System.Math.Abs(tile.Y - spawn.Y) <= 1)
                return true;
        }

        return false;
    }

    private static readonly ProtoId<KsMinigameModifierPrototype> AnyLoadout = "KsModifierAnyLoadout";
}
