#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Gathering;
using Content.Client._KS14.PredictedSpawning;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared.Gatherable;
using Content.Shared.Gatherable.Components;
using Content.Shared.Input;
using Content.Shared.Projectiles;
using Content.Shared.Trigger.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Mining;

/// <summary>
///     Predicted gathering: direct activation and a kept plasma-cutter bolt both gather on the predicting client ahead
///         of the server, with deterministic loot (same prototype and offset on both sides), the rock deleted/detached
///         until the server deletes it, placeholders handed over to the server's loot, and no duplicate sounds.
/// </summary>
[TestOf(typeof(GatherableSystem))]
public sealed class KsPredictedGatheringTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode and hands, to fire a gun

    private const string RockBase = "KsGatherTestRockBase";
    private const string DirectRockProto = "KsGatherTestRockDirect";
    private const string LootRockProto = "KsGatherTestRock";
    private const string WeightedRockProto = "KsGatherTestWeightedRock";
    private const string LootAProto = "KsGatherTestLootA";
    private const string LootBProto = "KsGatherTestLootB";
    private const string LootCProto = "KsGatherTestLootC";
    private const string LootDProto = "KsGatherTestLootD";
    private const string TestGunProto = "KsGatherTestGun";
    private const string TestBoltProto = "KsGatherTestBolt";
    private const string BreakStonePath = "/Audio/Effects/break_stone.ogg";

    private static readonly EntProtoId BulletPlasmaCutter = "BulletPlasmaCutter";
    private static readonly EntProtoId WeaponPlasmaCutter = "WeaponPlasmaCutter";
    private static readonly EntProtoId AsteroidRock = "AsteroidRock";
    private static readonly EntProtoId AsteroidRockGibtonite = "AsteroidRockGibtonite";

    private readonly EntProtoId _directRock = DirectRockProto;
    private readonly EntProtoId _lootRock = LootRockProto;
    private readonly EntProtoId _weightedRock = WeightedRockProto;
    private readonly EntProtoId _lootA = LootAProto;
    private readonly EntProtoId _lootB = LootBProto;
    private readonly EntProtoId _lootC = LootCProto;
    private readonly EntProtoId _lootD = LootDProto;
    private readonly EntProtoId _testGun = TestGunProto;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {LootAProto}
  components:
  - type: Transform
    anchored: true
  - type: Sprite
    sprite: Objects/Misc/spaceshroom.rsi
    state: object

- type: entity
  parent: {LootAProto}
  id: {LootBProto}

- type: entity
  parent: {LootAProto}
  id: {LootCProto}

- type: entity
  parent: {LootAProto}
  id: {LootDProto}

- type: entity
  abstract: true
  parent: BaseStructure
  id: {RockBase}
  components:
  - type: Transform
    anchored: true
  - type: Sprite
    sprite: Structures/Walls/rock.rsi
    state: rock_asteroid
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.45,-0.45,0.45,0.45""
        hard: true
        mask:
        - FullTileMask
        layer:
        - WallLayer

- type: entity
  parent: {RockBase}
  id: {DirectRockProto}
  components:
  - type: Gatherable
    toolWhitelist:
      components:
      - Hands
    gatherOffset: 0.3
    loot:
      All: !type:GroupSelector
        children:
        - id: {LootAProto}
  - type: SoundOnGather

- type: entity
  parent: {RockBase}
  id: {LootRockProto}
  components:
  - type: Gatherable
    toolWhitelist:
      tags:
      - PlasmaCutter
    gatherOffset: 0.3
    loot:
      All: !type:GroupSelector
        children:
        - id: {LootAProto}
  - type: SoundOnGather

- type: entity
  parent: {RockBase}
  id: {WeightedRockProto}
  components:
  - type: Gatherable
    toolWhitelist:
      tags:
      - PlasmaCutter
    gatherOffset: 0.6
    loot:
      All: !type:GroupSelector
        children:
        - id: {LootAProto}
          weight: 1
        - id: {LootBProto}
          weight: 1
        - id: {LootCProto}
          weight: 1
        - id: {LootDProto}
          weight: 1
  - type: SoundOnGather

- type: entity
  parent: BaseItem
  id: {TestGunProto}
  components:
  - type: Item
  - type: Gun
    fireRate: 10
    minAngle: 0
    maxAngle: 0
    projectileSpeed: 25
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: Battery
    maxCharge: 1000
    startingCharge: 1000
  - type: BatteryAmmoProvider
    proto: {TestBoltProto}
    fireCost: 1

- type: entity
  parent: BulletPlasmaCutter
  id: {TestBoltProto}
  categories: [ HideSpawnMenu ]
  components:
  - type: TimedDespawn
    lifetime: 5
";

    private readonly record struct HeardSound(EntityUid? Excluded, bool ClientSide);

    private async Task SetTickBias(int ticks)
    {
        var clientConfig = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfig.SetCVar(CVars.NetPredictTickBias, ticks));
    }

    private async Task<List<EntityUid>> SpawnRocks(EntProtoId prototype, params Vector2[] offsets)
    {
        var uids = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            var origin = Position(SPlayer);
            foreach (var offset in offsets)
                uids.Add(SEntMan.SpawnEntity(prototype, origin.Offset(offset)));
        });
        await RunTicks(5);
        return uids;
    }

    private async Task<(NetEntity Net, NetCoordinates Coords)> NetOf(EntityUid serverUid)
    {
        var net = NetEntity.Invalid;
        NetCoordinates coords = default;
        await Server.WaitPost(() =>
        {
            net = SEntMan.GetNetEntity(serverUid);
            coords = SEntMan.GetNetCoordinates(Position(serverUid));
        });
        return (net, coords);
    }

    private async Task<NetEntity> PrepareShooter(string prototype)
    {
        var gunNet = await PlaceInHands(prototype);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown
        return gunNet;
    }

    private async Task Shoot(NetEntity gunNet, Vector2 direction, float distance = 40f)
    {
        var targetCoords = new NetCoordinates();
        await Server.WaitPost(() =>
        {
            var origin = Transform.GetWorldPosition(SPlayer);
            targetCoords = SEntMan.GetNetCoordinates(
                new EntityCoordinates(MapData.MapUid, origin + direction.Normalized() * distance));
        });

        await Client.WaitPost(() =>
        {
            CEntMan.RaisePredictiveEvent(new RequestShootEvent
            {
                Gun = gunNet,
                Coordinates = targetCoords,
            });
        });
    }

    private static List<EntityUid> FindPrototypeEntities(IEntityManager entMan, MapId mapId, params EntProtoId[] prototypes)
    {
        var ids = prototypes.Select(p => p.Id).ToHashSet();
        var result = new List<EntityUid>();
        var query = entMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var meta, out var transform))
        {
            if (transform.MapID != mapId || entMan.IsQueuedForDeletion(uid))
                continue;

            if (meta.EntityPrototype is { } prototype && ids.Contains(prototype.ID))
                result.Add(uid);
        }

        return result;
    }

    private static Vector2 MapPosition(IEntityManager entMan, EntityUid uid)
        => entMan.System<SharedTransformSystem>().GetMapCoordinates(uid).Position;

    private static bool IsDetachedOnClient(IEntityManager entMan, EntityUid clientRock)
    {
        return entMan.IsQueuedForDeletion(clientRock) ||
               (entMan.TryGetComponent<MetaDataComponent>(clientRock, out var meta) &&
                (meta.Flags & MetaDataFlags.Detached) != 0);
    }

    private static List<(EntityUid Uid, string Proto, Vector2 Position)> CollectPlaceholders(IEntityManager entMan, MapId mapId)
    {
        var transformSystem = entMan.System<SharedTransformSystem>();
        var result = new List<(EntityUid, string, Vector2)>();
        var query = entMan.AllEntityQueryEnumerator<KsTilePlaceholderComponent>();
        while (query.MoveNext(out var uid, out var placeholder))
        {
            if (placeholder.Superseded || entMan.IsQueuedForDeletion(uid))
                continue;

            var meta = entMan.GetComponent<MetaDataComponent>(uid);
            var prototypeId = meta.EntityPrototype?.ID;
            if (prototypeId == null)
                continue;

            var coords = transformSystem.GetMapCoordinates(uid);
            if (coords.MapId != mapId)
                continue;

            result.Add((uid, prototypeId, coords.Position));
        }

        return result;
    }

    private static void CollectSounds(IEntityManager entMan, MapId mapId, Dictionary<EntityUid, HeardSound> heard)
    {
        var query = entMan.AllEntityQueryEnumerator<AudioComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var audio, out var transform))
        {
            if (transform.MapID == mapId && audio.FileName == BreakStonePath)
                heard.TryAdd(uid, new HeardSound(audio.ExcludedEntity, entMan.IsClientSide(uid)));
        }
    }

    private static void AssertLootMatches(
        IReadOnlyList<(string Proto, Vector2 Position)> predicted,
        IReadOnlyList<(string Proto, Vector2 Position)> confirmed,
        string what)
    {
        Assert.That(confirmed, Has.Count.EqualTo(predicted.Count), $"{what}: wrong number of loot entities");
        var unmatched = confirmed.ToList();
        foreach (var (proto, position) in predicted)
        {
            var matchIndex = unmatched.FindIndex(actual =>
                actual.Proto == proto && Vector2.Distance(actual.Position, position) < 0.001f);
            Assert.That(matchIndex, Is.GreaterThanOrEqualTo(0),
                $"{what}: no server loot matched the client prediction {proto} at {position}; server had {string.Join(", ", unmatched)}");
            unmatched.RemoveAt(matchIndex);
        }
    }

    [Test]
    public async Task ClientPredictsDirectGather()
    {
        await SetTickBias(4);
        var rockUid = (await SpawnRocks(_directRock, new Vector2(1f, 0f))).Single();
        var (rockNet, rockCoords) = await NetOf(rockUid);
        var clientRock = EntityUid.Invalid;
        await Client.WaitPost(() => clientRock = ToClient(rockNet));

        var clientHeard = new Dictionary<EntityUid, HeardSound>();
        var serverHeard = new Dictionary<EntityUid, HeardSound>();
        var predictedLoot = new List<(string Proto, Vector2 Position)>();

        await SetKey(ContentKeyFunctions.ActivateItemInWorld, BoundKeyState.Down, rockCoords, rockNet);
        await Client.WaitRunTicks(2);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(clientRock) && !CEntMan.IsQueuedForDeletion(clientRock), Is.False,
                "the client did not remove the gathered rock locally");
            var loots = FindPrototypeEntities(CEntMan, MapId, _lootA);
            Assert.That(loots, Has.Count.EqualTo(1), "the client did not predict exactly one loot entity");
            predictedLoot.Add((_lootA.Id, MapPosition(CEntMan, loots[0])));
            CollectSounds(CEntMan, MapId, clientHeard);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(rockUid), "the server ran before the client finished predicting, so this proves nothing");
            Assert.That(FindPrototypeEntities(SEntMan, MapId, _lootA), Is.Empty, "the server spawned loot before it ran the interaction");
        });

        await SetKey(ContentKeyFunctions.ActivateItemInWorld, BoundKeyState.Up, rockCoords, rockNet);
        for (var tick = 0; tick < 20; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => CollectSounds(SEntMan, MapId, serverHeard));
            await Client.WaitPost(() => CollectSounds(CEntMan, MapId, clientHeard));
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(rockUid), Is.False, "the server never gathered the rock");
            var serverLoots = FindPrototypeEntities(SEntMan, MapId, _lootA);
            Assert.That(serverLoots, Has.Count.EqualTo(1), "the server did not spawn exactly one loot entity");
            AssertLootMatches(predictedLoot, new List<(string, Vector2)> { (_lootA.Id, MapPosition(SEntMan, serverLoots[0])) },
                "direct gather loot");
        });

        await Client.WaitAssertion(() =>
        {
            var visibleLoots = FindPrototypeEntities(CEntMan, MapId, _lootA)
                .Where(uid => CEntMan.GetComponent<SpriteComponent>(uid).Visible)
                .ToList();
            Assert.That(visibleLoots, Has.Count.EqualTo(1), "the client ended with a duplicate or missing loot entity");
            Assert.That(CollectPlaceholders(CEntMan, MapId), Is.Empty, "a direct gather left a placeholder behind");
        });

        Assert.Multiple(() =>
        {
            Assert.That(serverHeard, Has.Count.EqualTo(1), "the server should play the gather sound once");
            Assert.That(serverHeard.Values.Single().Excluded, Is.EqualTo(SPlayer),
                "the server's gather sound should leave out the gatherer, whose client played it");
            Assert.That(clientHeard, Has.Count.EqualTo(1), "the gatherer should hear the gather sound once");
            Assert.That(clientHeard.Values.Single().ClientSide, Is.True, "the gatherer's sound should be the client's predicted one");
        });
    }

    [Test]
    public async Task SameTickDirectGathersGetDistinctSeededLoot()
    {
        await SetTickBias(4);
        var rocks = await SpawnRocks(_directRock, new Vector2(1f, 0f), new Vector2(0f, 1f));
        var rockANet = NetEntity.Invalid;
        var rockBNet = NetEntity.Invalid;
        var rockACoords = new NetCoordinates();
        var rockBCoords = new NetCoordinates();
        await Server.WaitPost(() =>
        {
            rockANet = SEntMan.GetNetEntity(rocks[0]);
            rockBNet = SEntMan.GetNetEntity(rocks[1]);
            rockACoords = SEntMan.GetNetCoordinates(Position(rocks[0]));
            rockBCoords = SEntMan.GetNetCoordinates(Position(rocks[1]));
        });

        // Both activations on one client tick, so the two rocks share a tick seed input and differ only by net id.
        await SetKey(ContentKeyFunctions.ActivateItemInWorld, BoundKeyState.Down, rockACoords, rockANet);
        await SetKey(ContentKeyFunctions.ActivateItemInWorld, BoundKeyState.Up, rockACoords, rockANet);
        await SetKey(ContentKeyFunctions.ActivateItemInWorld, BoundKeyState.Down, rockBCoords, rockBNet);
        await SetKey(ContentKeyFunctions.ActivateItemInWorld, BoundKeyState.Up, rockBCoords, rockBNet);
        await Client.WaitRunTicks(2);

        var predicted = new List<(string Proto, Vector2 Position)>();
        await Client.WaitAssertion(() =>
        {
            var loots = FindPrototypeEntities(CEntMan, MapId, _lootA);
            Assert.That(loots, Has.Count.EqualTo(2), "the client did not predict one loot per rock");
            predicted.AddRange(loots.Select(uid => (_lootA.Id, MapPosition(CEntMan, uid))));
            Assert.That(Vector2.Distance(predicted[0].Position, predicted[1].Position), Is.GreaterThan(0.01f),
                "two rocks gathered on the same tick got the same seeded loot offset");
        });

        await RunTicks(20);
        await Server.WaitAssertion(() =>
        {
            Assert.That(FindPrototypeEntities(SEntMan, MapId, _lootA), Has.Count.EqualTo(2), "the server did not spawn two loot entities");
            var serverLoots = FindPrototypeEntities(SEntMan, MapId, _lootA)
                .Select(uid => (_lootA.Id, MapPosition(SEntMan, uid)))
                .ToList();
            AssertLootMatches(predicted, serverLoots, "same-tick direct gather");
        });
    }

    [Test]
    public async Task KeptBoltPredictsGatherAndContinues()
    {
        await SetTickBias(4);
        var rocks = await SpawnRocks(_lootRock, new Vector2(2f, 0f), new Vector2(3.5f, 0f));
        var gunNet = await PrepareShooter(_testGun);
        var rockNets = new List<NetEntity>();
        await Server.WaitPost(() =>
        {
            foreach (var rock in rocks)
                rockNets.Add(SEntMan.GetNetEntity(rock));
        });
        var clientRocks = new List<EntityUid>();
        await Client.WaitPost(() =>
        {
            foreach (var net in rockNets)
                clientRocks.Add(ToClient(net));
        });

        ProtoMan.Index(BulletPlasmaCutter).TryGetComponent<GatheringProjectileComponent>(out var gatheringPrototype, Factory);
        Assert.That(gatheringPrototype, Is.Not.Null, "BulletPlasmaCutter has no GatheringProjectileComponent");
        var expectedAmount = gatheringPrototype!.Amount - rocks.Count;

        var placeholdersByProto = new List<(string Proto, Vector2 Position)>();
        var hiddenTicks = 0;
        var restoredBeforeServer = new List<int>();
        var markerFirstSeen = new Dictionary<EntityUid, int>();
        var keptBoltContinued = false;
        var clientHeard = new Dictionary<EntityUid, HeardSound>();
        var serverHeard = new Dictionary<EntityUid, HeardSound>();
        var clientPredictedBeforeServer = false;

        await Shoot(gunNet, Vector2.UnitX);
        for (var tick = 0; tick < 90; tick++)
        {
            await RunTicks(1);

            var currentTick = tick;
            var serverRocksAlive = false;
            await Server.WaitPost(() =>
            {
                CollectSounds(SEntMan, MapId, serverHeard);
                serverRocksAlive = rocks.Any(SEntMan.EntityExists);
            });

            await Client.WaitPost(() =>
            {
                CollectSounds(CEntMan, MapId, clientHeard);
                var placeholders = CollectPlaceholders(CEntMan, MapId);
                foreach (var placeholder in placeholders)
                {
                    if (!placeholdersByProto.Contains((placeholder.Proto, placeholder.Position)))
                        placeholdersByProto.Add((placeholder.Proto, placeholder.Position));
                }

                var anyMarker = false;
                for (var i = 0; i < clientRocks.Count; i++)
                {
                    var clientRock = clientRocks[i];
                    if (CEntMan.EntityExists(clientRock) && CEntMan.HasComponent<KsPredictedGatheredComponent>(clientRock))
                    {
                        anyMarker = true;
                        if (!markerFirstSeen.ContainsKey(clientRock))
                            markerFirstSeen[clientRock] = currentTick;
                        // Deletion is queued outside the collision handler, so allow the marker's first tick.
                        if (currentTick > markerFirstSeen[clientRock] && !IsDetachedOnClient(CEntMan, clientRock))
                            restoredBeforeServer.Add(currentTick);
                    }
                }

                if (serverRocksAlive && anyMarker)
                    hiddenTicks++;

                var keptBolt = FindKeptProjectile(CEntMan, CPlayer);
                if (keptBolt != null)
                {
                    if (anyMarker && !CEntMan.GetComponent<ProjectileComponent>(keptBolt.Value).ProjectileSpent)
                        keptBoltContinued = true;

                    if (CEntMan.HasComponent<GatheringProjectileComponent>(keptBolt.Value) &&
                        CEntMan.GetComponent<GatheringProjectileComponent>(keptBolt.Value).Amount <= expectedAmount)
                    {
                        keptBoltContinued = true;
                    }
                }

                if (serverRocksAlive && anyMarker && placeholders.Count > 0)
                    clientPredictedBeforeServer = true;
            });
        }

        await Server.WaitAssertion(() =>
        {
            foreach (var rock in rocks)
                Assert.That(SEntMan.EntityExists(rock), Is.False, "the server did not gather every rock in the bolt's path");

            var serverLoots = FindPrototypeEntities(SEntMan, MapId, _lootA)
                .Select(uid => (_lootA.Id, MapPosition(SEntMan, uid)))
                .ToList();
            Assert.That(serverLoots, Has.Count.EqualTo(rocks.Count), "the server did not spawn one loot per rock");

            var serverBolt = FindServerProjectile(SEntMan, SPlayer);
            Assert.That(serverBolt, Is.Not.Null, "the server's bolt is gone, so its amount cannot be checked");
            var serverAmount = SEntMan.GetComponent<GatheringProjectileComponent>(serverBolt!.Value).Amount;
            Assert.That(serverAmount, Is.EqualTo(expectedAmount), "the server's bolt did not spend one gathering amount per rock");
            Assert.That(SEntMan.GetComponent<KsPredictedSpawnComponent>(serverBolt.Value).Released, Is.False,
                "the server's bolt, which goes on through rock, was released to its shooter at a rock");
        });

        await Client.WaitAssertion(() =>
        {
            var visibleLoots = FindPrototypeEntities(CEntMan, MapId, _lootA)
                .Where(uid => CEntMan.GetComponent<SpriteComponent>(uid).Visible)
                .ToList();
            Assert.That(visibleLoots, Has.Count.EqualTo(rocks.Count), "the client ended with duplicate or missing loot");
            Assert.That(CollectPlaceholders(CEntMan, MapId), Is.Empty, "a loot placeholder was left behind after the server arrived");

            foreach (var rock in clientRocks)
                Assert.That(!CEntMan.EntityExists(rock), Is.True,
                    "a gathered rock outlived the server's deletion");

            var clientServerCopy = FindHiddenServerProjectile(CEntMan, CPlayer);
            if (clientServerCopy != null)
            {
                Assert.That(CEntMan.GetComponent<GatheringProjectileComponent>(clientServerCopy.Value).Amount,
                    Is.EqualTo(expectedAmount), "the client's copy of the server bolt has a different gathering amount");
            }

            var keptBolt = FindKeptProjectile(CEntMan, CPlayer);
            if (keptBolt != null)
            {
                Assert.That(CEntMan.GetComponent<GatheringProjectileComponent>(keptBolt.Value).Amount,
                    Is.EqualTo(expectedAmount), "the kept bolt's gathering amount does not match the server's");
            }
        });

        var serverLootPoints = new List<(string Proto, Vector2 Position)>();
        await Server.WaitAssertion(() =>
        {
            serverLootPoints.AddRange(FindPrototypeEntities(SEntMan, MapId, _lootA)
                .Select(uid => (_lootA.Id, MapPosition(SEntMan, uid))));
        });

        Assert.Multiple(() =>
        {
            Assert.That(placeholdersByProto, Is.Not.Empty, "no client loot placeholder was ever seen, so this proves nothing");
            Assert.That(clientPredictedBeforeServer, "the client never predicted the rock deleted with a placeholder");
            Assert.That(hiddenTicks, Is.GreaterThan(0), "the server never had a rock the client had already deleted");
            Assert.That(restoredBeforeServer, Is.Empty,
                $"a gathered rock was restored on the client before the server deleted it, on ticks {string.Join(", ", restoredBeforeServer)}");
            Assert.That(keptBoltContinued, "the kept bolt did not continue through the gathered rock");
            AssertLootMatches(placeholdersByProto, serverLootPoints, "kept bolt loot");

            Assert.That(serverHeard, Has.Count.EqualTo(rocks.Count), "the server should play one gather sound per rock");
            Assert.That(serverHeard.Values.All(sound => sound.Excluded == SPlayer), Is.True,
                "the server's gather sounds should all leave out the shooter, whose client played them");
            Assert.That(clientHeard, Has.Count.EqualTo(rocks.Count), "the shooter should hear one gather sound per rock");
            Assert.That(clientHeard.Values.All(sound => sound.ClientSide), Is.True,
                "the shooter's gather sounds should all be the client's predicted ones");
        });
    }

    [Test]
    public async Task KeptBoltPrimesGibtoniteOnServerOnly()
    {
        await SetTickBias(4);
        var rockUid = (await SpawnRocks(AsteroidRock, new Vector2(2f, 0f))).Single();
        var gibtoniteUid = (await SpawnRocks(AsteroidRockGibtonite, new Vector2(3.5f, 0f))).Single();
        var gunNet = await PrepareShooter(WeaponPlasmaCutter.Id);
        NetEntity rockNet = default;
        NetEntity gibtoniteNet = default;
        await Server.WaitPost(() =>
        {
            rockNet = SEntMan.GetNetEntity(rockUid);
            gibtoniteNet = SEntMan.GetNetEntity(gibtoniteUid);
        });
        var clientRock = EntityUid.Invalid;
        var clientGibtonite = EntityUid.Invalid;
        await Client.WaitPost(() =>
        {
            clientRock = ToClient(rockNet);
            clientGibtonite = ToClient(gibtoniteNet);
        });

        var sawClientRockDeleted = false;
        var clientPrimedBeforeServer = false;
        var serverPrimed = false;
        await Shoot(gunNet, Vector2.UnitX);

        for (var tick = 0; tick < 90; tick++)
        {
            await RunTicks(1);

            await Server.WaitPost(() =>
            {
                serverPrimed |= SEntMan.HasComponent<ActiveTimerTriggerComponent>(gibtoniteUid);
            });
            await Client.WaitPost(() =>
            {
                if (CEntMan.EntityExists(clientRock) &&
                    (CEntMan.HasComponent<KsPredictedGatheredComponent>(clientRock) || IsDetachedOnClient(CEntMan, clientRock)))
                {
                    sawClientRockDeleted = true;
                }

                if (!serverPrimed && CEntMan.EntityExists(clientGibtonite) &&
                    CEntMan.HasComponent<ActiveTimerTriggerComponent>(clientGibtonite))
                {
                    clientPrimedBeforeServer = true;
                }
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(rockUid), Is.False, "the bolt did not gather the rock in front of the gibtonite");
            Assert.That(SEntMan.HasComponent<ActiveTimerTriggerComponent>(gibtoniteUid), Is.True,
                "the server did not prime the gibtonite behind the gathered rock");
        });

        Assert.Multiple(() =>
        {
            Assert.That(sawClientRockDeleted, "the client never deleted the gathered rock, so this proves nothing about prediction");
            Assert.That(clientPrimedBeforeServer, Is.False, "the client primed the gibtonite before the server's state");
        });
    }

    [Test]
    public async Task OtherPlayersShotIsNotPredicted()
    {
        await SetTickBias(4);
        var rockUid = (await SpawnRocks(_lootRock, new Vector2(2f, 0f))).Single();
        var clientRock = EntityUid.Invalid;

        var boltUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var origin = Position(SPlayer);
            // Start the bolt beside the player, so it meets the rock without hitting the player first.
            boltUid = SEntMan.SpawnEntity(BulletPlasmaCutter, origin.Offset(new Vector2(1f, 0f)));
            SEntMan.System<SharedGunSystem>().ShootProjectile(boltUid, Vector2.UnitX, Vector2.Zero, gunUid: null, speed: 25f);
        });
        NetEntity rockNet = default;
        await Server.WaitPost(() => rockNet = SEntMan.GetNetEntity(rockUid));
        await Client.WaitPost(() => clientRock = ToClient(rockNet));

        var predictedAnything = false;
        var sawServerStateApplied = false;
        for (var tick = 0; tick < 60; tick++)
        {
            await RunTicks(1);

            await Client.WaitPost(() =>
            {
                if (CEntMan.EntityExists(clientRock) &&
                    (CEntMan.HasComponent<KsPredictedGatheredComponent>(clientRock) ||
                     IsDetachedOnClient(CEntMan, clientRock)))
                {
                    predictedAnything = true;
                }

                if (CollectPlaceholders(CEntMan, MapId).Count > 0)
                    predictedAnything = true;

                if (!CEntMan.EntityExists(clientRock))
                    sawServerStateApplied = true;
            });
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(rockUid), Is.False, "the server-shot bolt did not gather the rock");
            Assert.That(FindPrototypeEntities(SEntMan, MapId, _lootA), Has.Count.EqualTo(1),
                "the server did not spawn exactly one loot entity");
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(clientRock), Is.False, "the server's gather never reached the observing client");
            Assert.That(FindPrototypeEntities(CEntMan, MapId, _lootA), Has.Count.EqualTo(1),
                "the observing client has a duplicate or missing loot entity");
        });

        Assert.Multiple(() =>
        {
            Assert.That(sawServerStateApplied, "the observing client never saw the server's gather, so this proves nothing");
            Assert.That(predictedAnything, Is.False, "the observing client predicted another entity's shot's gather");
        });
    }

    [Test]
    public async Task WeightedLootSeedMatches()
    {
        await SetTickBias(4);
        var offsets = new Vector2[8];
        for (var i = 0; i < offsets.Length; i++)
            offsets[i] = new Vector2(2f + i * 2f, 0f);

        var rocks = await SpawnRocks(_weightedRock, offsets);
        var rockPositions = new List<Vector2>();
        await Server.WaitPost(() =>
        {
            foreach (var rock in rocks)
                rockPositions.Add(MapPosition(SEntMan, rock));
        });
        var gunNet = await PrepareShooter(_testGun);

        var predictedByRock = new Dictionary<int, (string Proto, Vector2 Position)>();
        await Shoot(gunNet, Vector2.UnitX, distance: 60f);
        for (var tick = 0; tick < 150; tick++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                foreach (var (_, proto, position) in CollectPlaceholders(CEntMan, MapId))
                {
                    var rockIndex = NearestRock(rockPositions, position);
                    if (rockIndex >= 0 && Vector2.Distance(rockPositions[rockIndex], position) <= 1f)
                        predictedByRock.TryAdd(rockIndex, (proto, position));
                }
            });
        }

        var confirmedByRock = new Dictionary<int, (string Proto, Vector2 Position)>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(rocks.All(rock => !SEntMan.EntityExists(rock)), Is.True, "the bolt did not gather every weighted rock");
            foreach (var uid in FindPrototypeEntities(SEntMan, MapId, _lootA, _lootB, _lootC, _lootD))
            {
                var position = MapPosition(SEntMan, uid);
                var rockIndex = NearestRock(rockPositions, position);
                Assert.That(rockIndex, Is.GreaterThanOrEqualTo(0), "a loot entity was not near any rock");
                Assert.That(Vector2.Distance(rockPositions[rockIndex], position), Is.LessThanOrEqualTo(1f),
                    "a loot entity was too far from its rock");
                confirmedByRock.TryAdd(rockIndex, (SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID, position));
            }
        });

        Assert.Multiple(() =>
        {
            Assert.That(confirmedByRock, Has.Count.EqualTo(rocks.Count), "the server did not spawn one loot per weighted rock");
            Assert.That(predictedByRock, Has.Count.EqualTo(rocks.Count), "the client did not predict one placeholder per rock");
            Assert.That(confirmedByRock.Values.Select(value => value.Proto).Distinct().Count(), Is.GreaterThan(1),
                "the weighted table rolled only one outcome, so this does not test the weighted seed");

            foreach (var (rockIndex, predicted) in predictedByRock)
            {
                Assert.That(confirmedByRock.TryGetValue(rockIndex, out var confirmed), Is.True,
                    $"rock {rockIndex} had a client placeholder but no server loot");
                Assert.That(confirmed.Proto, Is.EqualTo(predicted.Proto),
                    $"rock {rockIndex}: client placeholder and server loot prototypes differ");
                Assert.That(Vector2.Distance(confirmed.Position, predicted.Position), Is.LessThan(0.001f),
                    $"rock {rockIndex}: client placeholder and server loot offsets differ by {Vector2.Distance(confirmed.Position, predicted.Position)}");
            }
        });
    }

    private static int NearestRock(IReadOnlyList<Vector2> rockPositions, Vector2 position)
    {
        var bestIndex = -1;
        var bestDistance = float.PositiveInfinity;
        for (var i = 0; i < rockPositions.Count; i++)
        {
            var distance = Vector2.Distance(rockPositions[i], position);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            bestIndex = i;
        }

        return bestIndex;
    }

    private static EntityUid? FindServerProjectile(IEntityManager entMan, EntityUid shooter)
    {
        var query = entMan.AllEntityQueryEnumerator<ProjectileComponent>();
        while (query.MoveNext(out var uid, out var projectile))
        {
            if (projectile.Shooter == shooter && !entMan.IsQueuedForDeletion(uid))
                return uid;
        }

        return null;
    }

    private static EntityUid? FindKeptProjectile(IEntityManager entMan, EntityUid shooter)
    {
        var query = entMan.AllEntityQueryEnumerator<ProjectileComponent>();
        while (query.MoveNext(out var uid, out var projectile))
        {
            if (projectile.Shooter == shooter &&
                !entMan.IsQueuedForDeletion(uid) &&
                entMan.HasComponent<KsKeptPredictedSpawnComponent>(uid))
            {
                return uid;
            }
        }

        return null;
    }

    private static EntityUid? FindHiddenServerProjectile(IEntityManager entMan, EntityUid shooter)
    {
        var query = entMan.AllEntityQueryEnumerator<ProjectileComponent>();
        while (query.MoveNext(out var uid, out var projectile))
        {
            if (projectile.Shooter == shooter &&
                !entMan.IsQueuedForDeletion(uid) &&
                !entMan.IsClientSide(uid) &&
                !entMan.HasComponent<KsKeptPredictedSpawnComponent>(uid))
            {
                return uid;
            }
        }

        return null;
    }
}
