#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     Two plain test maps, one of which the tests turn into a hallucination zone, and the mobs that go there.
///         The intervals are far longer than any test runs, so the only events are the ones a test brings about.
/// </summary>
public abstract class KsHallucinationTestBase : GameTest
{
    protected readonly EntProtoId Mob = "KsHallucinationTestMob";

    protected readonly ProtoId<KsHallucinationProfilePrototype> Profile = "KsHallucinationTestProfile";
    protected readonly ProtoId<KsHallucinationPrototype> Sound = "KsHallucinationTestSound";
    protected readonly ProtoId<KsHallucinationPrototype> CreditedLine = "KsHallucinationTestCredited";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsHallucinationTestMob
  components:
  - type: MobState

- type: entity
  id: KsHallucinationTestMutedMob
  parent: KsHallucinationTestMob
  components:
  - type: Muted

- type: entity
  id: KsHallucinationTestLocker
  components:
  - type: ContainerContainer
    containers:
      test: !type:Container

- type: ksHallucination
  id: KsHallucinationTestSound
  kind: !type:KsSoundHallucination
    sound:
      path: /Audio/Effects/adminhelp.ogg

- type: ksHallucination
  id: KsHallucinationTestOtherSound
  kind: !type:KsSoundHallucination
    sound:
      path: /Audio/Effects/adminhelp.ogg

- type: ksHallucination
  id: KsHallucinationTestCredited
  kind: !type:KsSpeechHallucination
    lines: SpaceVillainVerbsFight
    source: RealPlayer

- type: ksHallucinationProfile
  id: KsHallucinationTestProfile
  stages:
  - after: 0
    minInterval: 1000
    maxInterval: 2000
    pool:
      KsHallucinationTestSound: 1
  - after: 5000
    minInterval: 3000
    maxInterval: 4000
    pool:
      KsHallucinationTestOtherSound: 1
";

    protected TestMapData Outside = default!;
    protected TestMapData Zone = default!;

    /// <summary>
    ///     Every hallucination message the one real client has received.
    /// </summary>
    protected List<KsPrivateHallucinationEvent> Received => CEntMan.System<KsHallucinationListenerSystem>().Received;

    protected async Task SetUpMapsAsync(bool zoned = true)
    {
        Outside = await Pair.CreateTestMap();
        Zone = await Pair.CreateTestMap();
        await Client.WaitPost(() => Received.Clear());

        if (zoned)
            await AddZoneAsync();
    }

    protected async Task AddZoneAsync()
    {
        await Server.WaitPost(() =>
        {
            var zoneComponent = new KsHallucinationZoneComponent { Profile = Profile };
            SEntMan.AddComponent(Zone.MapUid, zoneComponent);
        });
        await Pair.RunTicksSync(3);
    }

    /// <summary>
    ///     Makes every tile up to <paramref name="radius"/> from the map's first one a <paramref name="tile"/>.
    /// </summary>
    protected async Task LayFloorAsync(TestMapData map, int radius, string tile = "Plating")
    {
        await Server.WaitPost(() =>
        {
            var tileId = new Tile(Server.ResolveDependency<ITileDefinitionManager>()[tile].TileId);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -radius; x <= radius; x++)
            {
                for (var y = -radius; y <= radius; y++)
                {
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), tileId);
                }
            }
        });
        await Pair.RunTicksSync(3);
    }

    protected static EntityCoordinates At(TestMapData map, float offset = 0f)
        => new(map.Grid, new Vector2(0.5f + offset, 0.5f));

    /// <summary>
    ///     Spawns a mob and gives it to <paramref name="session"/>, if there is one.
    /// </summary>
    protected async Task<EntityUid> SpawnAsync(EntityCoordinates coordinates, ICommonSession? session = null, string? prototype = null)
    {
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(prototype ?? Mob, coordinates);
            if (session != null)
                Server.PlayerMan.SetAttachedEntity(session, uid);
        });
        await Pair.RunTicksSync(3);
        return uid;
    }

    protected async Task MoveAsync(EntityUid uid, EntityCoordinates coordinates)
    {
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(uid, coordinates));
        await Pair.RunTicksSync(3);
    }

    protected async Task AssertVictimAsync(EntityUid uid, bool expected, string because)
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<KsHallucinationVictimComponent>(uid), Is.EqualTo(expected), because));
    }
}

/// <summary>
///     Keeps what a client is sent. The server has it too, and receives nothing.
/// </summary>
public sealed partial class KsHallucinationListenerSystem : EntitySystem
{
    public readonly List<KsPrivateHallucinationEvent> Received = new();

    [SubscribeNetworkEvent]
    private void OnHallucination(KsPrivateHallucinationEvent message)
    {
        Received.Add(message);
    }
}
