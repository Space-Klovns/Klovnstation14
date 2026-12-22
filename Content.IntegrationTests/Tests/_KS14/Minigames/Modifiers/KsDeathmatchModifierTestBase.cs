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

/// <summary>Shared setup for the modifier tests: the test modifiers, and a match started with some of them picked.</summary>
public abstract class KsDeathmatchModifierTestBase : KsDeathmatchTestBase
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
- type: ksMinigameModifier
  id: KsTestDmRegen
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 9
  slider:
    min: 0.5
    max: 10
    step: 0.5
    default: 2
    format: ks-minigame-modifier-format-per-second
  playerComponents:
  - type: KsModifierRegen

- type: ksMinigameModifier
  id: KsTestDmParaplegic
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 10
  playerComponents:
  - type: KsModifierParaplegic

- type: ksMinigameModifier
  id: KsTestDmShelling
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 11
  slider:
    min: 1
    max: 600
    step: 1
    default: 600
    format: ks-minigame-modifier-format-seconds
  arenaComponents:
  - type: KsModifierShelling
    pod: KsMortarShell

- type: ksMinigameModifier
  id: KsTestDmMonsterPods
  name: ks-minigames-random
  description: ks-minigames-random
  minigames: [ KsDeathmatch ]
  order: 12
  slider:
    min: 1
    max: 600
    step: 1
    default: 1
    format: ks-minigame-modifier-format-seconds
  arenaComponents:
  - type: KsModifierMonsterPods
    mobs: KsTestDmGhostRoleMobs

- type: weightedRandomEntity
  id: KsTestDmGhostRoleMobs
  weights:
    KsTestDmGhostRoleMob: 1

- type: entity
  id: KsTestDmGhostRoleMob
  components:
  - type: MindContainer
  - type: MobState
  - type: GhostRole
    name: ks-minigames-random
    description: ks-minigames-random
  - type: GhostTakeoverAvailable
";

    protected readonly ProtoId<KsMinigameModifierPrototype> Speed = "KsTestDmSpeed";
    protected readonly ProtoId<KsMinigameModifierPrototype> Minefield = "KsTestDmMinefield";
    protected readonly ProtoId<KsMinigameModifierPrototype> Health = "KsTestDmHealth";
    protected readonly ProtoId<KsMinigameModifierPrototype> Tenacity = "KsTestDmTenacity";
    protected readonly ProtoId<KsMinigameModifierPrototype> NoKnockdown = "KsTestDmNoKnockdown";
    protected readonly ProtoId<KsMinigameModifierPrototype> ExplosiveDeath = "KsTestDmExplosiveDeath";
    protected readonly ProtoId<KsMinigameModifierPrototype> Teleports = "KsTestDmTeleports";
    protected readonly ProtoId<KsMinigameModifierPrototype> Trail = "KsTestDmTrail";
    protected readonly ProtoId<KsMinigameModifierPrototype> Aim = "KsTestDmAim";
    protected readonly ProtoId<KsMinigameModifierPrototype> Regen = "KsTestDmRegen";
    protected readonly ProtoId<KsMinigameModifierPrototype> Paraplegic = "KsTestDmParaplegic";
    protected readonly ProtoId<KsMinigameModifierPrototype> Shelling = "KsTestDmShelling";
    protected readonly ProtoId<KsMinigameModifierPrototype> MonsterPods = "KsTestDmMonsterPods";
    protected readonly EntProtoId GhostRoleMob = "KsTestDmGhostRoleMob";
    protected readonly EntProtoId MortarShell = "KsMortarShell";
    protected readonly EntProtoId LandMine = "KsMinigameLandMine";
    protected readonly EntProtoId Forcefield = "KsMinigameForcefield";
    protected readonly EntProtoId ThresholdMob = "KsTestDmThresholdMob";
    protected readonly EntProtoId DamageableMob = "KsTestDmDamageableMob";

    protected KsMinigameModifierSystem Modifiers => SEntMan.System<KsMinigameModifierSystem>();
    protected KsMinigameOptionsSystem Options => SEntMan.System<KsMinigameOptionsSystem>();

    protected async Task<T> OnServer<T>(System.Func<T> action)
    {
        T result = default!;
        await Server.WaitPost(() => result = action());
        return result;
    }

    /// <summary>A match whose host has already picked the given modifiers (id to slider value).</summary>
    protected Task<Entity<KsDeathmatchComponent>> StartMatchWith(
        List<KsDeathmatchTestBase.Fighter> fighters,
        params (ProtoId<KsMinigameModifierPrototype> Id, float Value)[] modifiers)
        => StartMatchWith(fighters, [], modifiers);

    /// <summary>A match whose host has already chosen the given settings (option id to value) and modifiers.</summary>
    protected async Task<Entity<KsDeathmatchComponent>> StartMatchWith(
        List<KsDeathmatchTestBase.Fighter> fighters,
        (string Option, string Value)[] settings,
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
            foreach (var (option, value) in settings)
                Assert.That(Lobbies.SetSetting(host, option, value), Is.Null, $"the setting {option} is chosen");
            foreach (var (id, value) in modifiers)
                Assert.That(Lobbies.SetModifier(host, id, true, value), Is.Null, $"the modifier {id} is chosen");

            Assert.That(Lobbies.CanStart(lobby), Is.Null, "the lobby can start");
            Lobbies.BeginGame(lobby);
            match = (lobby.Owner, SEntMan.GetComponent<KsDeathmatchComponent>(lobby));
        });
        await Pair.RunTicksSync(3);
        return match;
    }

    /// <summary>Every floor tile's indices and type id, sorted, so an explosion that breaks a tile changes the snapshot.</summary>
    protected List<string> FloorTileTypeIds(EntityUid arena)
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

    protected List<EntityUid> PrototypeEntities(EntityUid map, EntProtoId prototype)
    {
        var entities = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var metadata, out var transform))
        {
            if (transform.MapUid == map && metadata.EntityPrototype?.ID == prototype.Id)
                entities.Add(uid);
        }

        return entities;
    }

    protected HashSet<Vector2i> SpawnTiles(EntityUid arena)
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

    protected Vector2i TileOf(EntityUid uid)
    {
        var transform = SEntMan.GetComponent<TransformComponent>(uid);
        var grid = transform.GridUid!.Value;
        var gridComp = SEntMan.GetComponent<MapGridComponent>(grid);
        return SEntMan.System<SharedMapSystem>().LocalToTile(grid, gridComp, transform.Coordinates);
    }

    protected static bool IsNearSpawn(Vector2i tile, HashSet<Vector2i> spawnTiles)
    {
        foreach (var spawn in spawnTiles)
        {
            if (System.Math.Abs(tile.X - spawn.X) <= 1 && System.Math.Abs(tile.Y - spawn.Y) <= 1)
                return true;
        }

        return false;
    }

    /// <summary>Whether the entity sits on the centre of its tile, not on the corner four tiles share.</summary>
    protected bool IsOnTileCentre(EntityUid uid)
    {
        var position = SEntMan.GetComponent<TransformComponent>(uid).LocalPosition;
        return System.MathF.Abs(position.X - System.MathF.Floor(position.X) - 0.5f) < 0.01f
               && System.MathF.Abs(position.Y - System.MathF.Floor(position.Y) - 0.5f) < 0.01f;
    }
}
