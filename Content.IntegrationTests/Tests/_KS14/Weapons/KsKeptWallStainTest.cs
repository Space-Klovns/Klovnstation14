#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.OverlayStains;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.BloodSpray;
using Content.Shared._KS14.OverlayStains;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     The blood a shooter's own bullet sprays on the wall behind what it hits is on their screen at once, as the blood on
///         the floor is (<see cref="KsGunHitPredictionTest.ShootersBloodStainsStayPutAndMatchTheServers"/>), and gives way
///         to the server's.
/// </summary>
[TestOf(typeof(KsKeptPredictedStainsSystem))]
public sealed class KsKeptWallStainTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode and hands, to fire a gun

    private const string TestGun = "KsKeptWallStainTestGun";
    private const string TestBleeder = "KsKeptWallStainTestBleeder";
    private const string TestWall = "KsKeptWallStainTestWall";
    private const string TestBleedSet = "KsKeptWallStainTestBleedSet";

    private readonly EntProtoId _testBleeder = TestBleeder;
    private readonly EntProtoId _testWall = TestWall;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {TestGun}
  components:
  - type: Item
  - type: Gun
    fireRate: 2
    minAngle: 0
    maxAngle: 0
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BasicEntityAmmoProvider
    proto: CartridgePistol
    capacity: 10
    count: 10

- type: damageModifierSet
  id: {TestBleedSet}
  coefficients:
    Piercing: 1

- type: entity
  id: {TestBleeder}
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        hard: true
        layer:
        - MobLayer
        mask:
        - MobMask
  - type: Damageable
  - type: Injurable
  - type: SolutionContainerManager
  - type: Bloodstream
    damageBleedModifiers: {TestBleedSet}
    bloodlossDamage:
      types:
        Bloodloss: 1
    bloodlossHealDamage:
      types:
        Bloodloss: -1

- type: entity
  id: {TestWall}
  components:
  - type: Stainable
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        hard: true
        layer:
        - WallLayer
        mask:
        - FullTileMask
";

    /// <summary>
    ///     Something that bleeds, in front of the player, with a column of walls close behind it.
    /// </summary>
    private async Task<(EntityUid BleederUid, List<EntityUid> WallUids)> SpawnBleederAgainstWall()
    {
        var bleederUid = EntityUid.Invalid;
        var wallUids = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            var bleederPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer) + new Vector2(3f, 0f);
            bleederUid = SEntMan.SpawnEntity(_testBleeder, new MapCoordinates(bleederPosition, MapData.MapId));
            for (var offsetY = -2; offsetY <= 2; offsetY++)
                wallUids.Add(SEntMan.SpawnEntity(_testWall, new MapCoordinates(bleederPosition + new Vector2(0.9f, offsetY), MapData.MapId)));
        });
        await RunTicks(5); // to the client

        return (bleederUid, wallUids);
    }

    private List<StainData> ClientKeptStains(IEnumerable<EntityUid> serverWallUids)
    {
        return serverWallUids
            .SelectMany(wallUid => CEntMan.TryGetComponent<KsKeptPredictedStainsComponent>(ToClient(wallUid), out var keptComponent) ? keptComponent.Stains : [])
            .Select(kept => kept.Stain)
            .ToList();
    }

    private List<StainData> ClientServerStains(IEnumerable<EntityUid> serverWallUids)
    {
        return serverWallUids
            .SelectMany(wallUid => CEntMan.TryGetComponent<StainedComponent>(ToClient(wallUid), out var stainedComponent) ? stainedComponent.Stains : [])
            .ToList();
    }

    /// <summary>
    ///     Sprays blood on the walls on the client alone, as the hit of its kept copy of a bullet does.
    /// </summary>
    private async Task<List<StainData>> SprayKeptOnTheClient(EntityUid bleederUid, List<EntityUid> wallUids)
    {
        List<StainData> kept = [];
        await Client.WaitAssertion(() =>
        {
            var bloodSpraySystem = CEntMan.System<BloodSpraySystem>();
            using (bloodSpraySystem.BeginHit(seed: 1, kept: true))
                bloodSpraySystem.HandleBleedEffects(ToClient(bleederUid), 20f, ToClient(SPlayer));

            kept = ClientKeptStains(wallUids);
            Assert.That(kept, Is.Not.Empty, "the spray reached no wall, so this proves nothing");
            Assert.That(ClientServerStains(wallUids), Is.Empty, "the kept hit wrote networked stains");
        });

        return kept;
    }

    /// <summary>
    ///     One shot: the wall is stained on the shooter's client before the server's stain is there, the stain never goes and
    ///         is never shown twice, and the server's own, the same one, is what is left.
    /// </summary>
    [Test]
    public async Task ShootersWallStainIsThereAtOnceAndGivesWayToTheServers()
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, 4));

        var gunNetEntity = await PlaceInHands(TestGun);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown

        var (bleederUid, wallUids) = await SpawnBleederAgainstWall();
        await Client.WaitPost(() =>
        {
            CEntMan.RaisePredictiveEvent(new RequestShootEvent
            {
                Gun = gunNetEntity,
                Coordinates = SEntMan.GetNetCoordinates(new EntityCoordinates(bleederUid, new Vector2(30f, 0f))),
            });
        });

        List<StainData>? predicted = null;
        var ticks = (int)(3f * (float)Server.ResolveDependency<IGameTiming>().TickRate);
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicks(1);
            await Client.WaitAssertion(() =>
            {
                var kept = ClientKeptStains(wallUids);
                var served = ClientServerStains(wallUids);
                if (predicted == null)
                {
                    Assert.That(served, Is.Empty, $"tick {tick}: the server's stain was there before the shooter's client showed one");
                    if (kept.Count > 0)
                        predicted = kept;

                    return;
                }

                Assert.That(kept.Count + served.Count, Is.EqualTo(predicted.Count),
                    $"tick {tick}: {predicted.Count} stains were predicted, {kept.Count} are kept and {served.Count} are the server's");
            });
        }

        Assert.That(predicted, Is.Not.Null, "the shooter's client never kept a predicted stain on the wall");

        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientKeptStains(wallUids), Is.Empty, "a predicted stain is still kept");

            var served = ClientServerStains(wallUids);
            Assert.That(served, Has.Count.EqualTo(predicted!.Count), "the server's stains never reached the client");
            foreach (var predictedStain in predicted)
            {
                Assert.That(served.Any(servedStain =>
                        servedStain.Texture.Equals(predictedStain.Texture) &&
                        servedStain.Color == predictedStain.Color &&
                        servedStain.Rotation == predictedStain.Rotation &&
                        servedStain.Direction == predictedStain.Direction &&
                        Vector2.Distance(servedStain.Offset, predictedStain.Offset) < 0.1f),
                    "no stain of the server's is the predicted one");
            }
        });
    }

    /// <summary>
    ///     A stain the server never applies goes from the client by itself, and other hits' stains do not take its place.
    /// </summary>
    [Test]
    public async Task WallStainTheServerNeverAppliesGoes()
    {
        var (bleederUid, wallUids) = await SpawnBleederAgainstWall();
        var kept = await SprayKeptOnTheClient(bleederUid, wallUids);

        // Another hit's stains, on every wall.
        await Server.WaitPost(() =>
        {
            foreach (var wallUid in wallUids)
                SEntMan.System<StainSystem>().ApplyOffsetStain(wallUid, Vector2.UnitX, Color.Blue, rotationScale: 0f);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientServerStains(wallUids), Is.Not.Empty, "the other stains never arrived, so this proves nothing");
            Assert.That(ClientKeptStains(wallUids), Has.Count.EqualTo(kept.Count), "another hit's stain took the predicted one's place");
        });

        await RunSeconds(10f);
        await Client.WaitAssertion(() => Assert.That(ClientKeptStains(wallUids), Is.Empty, "the server never applied the stain, and it is still shown"));
    }

    /// <summary>
    ///     The server's stain of a hit takes the predicted one's place where the two sides did not quite agree: in another
    ///         colour on the same wall (the blood had changed), or in the same colour on the next wall along (the bleeder
    ///         had moved).
    /// </summary>
    [Test]
    public async Task ServersStainTakesThePredictedOnesPlaceWhereTheyDiffer([Values] bool onNextWall)
    {
        var (bleederUid, wallUids) = await SpawnBleederAgainstWall();
        await SprayKeptOnTheClient(bleederUid, wallUids);

        var served = new List<(EntityUid WallUid, Color Color, float Rotation)>();
        await Client.WaitPost(() =>
        {
            for (var i = 0; i < wallUids.Count; i++)
            {
                foreach (var stain in ClientKeptStains([wallUids[i]]))
                {
                    var nextWallUid = wallUids[i == 0 ? 1 : i - 1];
                    served.Add(onNextWall ? (nextWallUid, stain.Color, 0f) : (wallUids[i], Color.Blue, stain.Rotation));
                }
            }
        });
        await Server.WaitPost(() =>
        {
            foreach (var (wallUid, color, rotation) in served)
                SEntMan.System<StainSystem>().ApplyOffsetStain(wallUid, Vector2.UnitX, color, rotationScale: rotation);
        });

        // Together only until the state arrives: never on the same tick.
        for (var tick = 0; tick < 10; tick++)
        {
            await RunTicks(1);
            await Client.WaitAssertion(() =>
            {
                if (ClientServerStains(wallUids).Count > 0)
                    Assert.That(ClientKeptStains(wallUids), Is.Empty, $"tick {tick}: the predicted stain is shown beside the server's");
            });
        }

        await Client.WaitAssertion(() => Assert.That(ClientServerStains(wallUids), Is.Not.Empty, "the server's stain never arrived, so this proves nothing"));
    }
}
