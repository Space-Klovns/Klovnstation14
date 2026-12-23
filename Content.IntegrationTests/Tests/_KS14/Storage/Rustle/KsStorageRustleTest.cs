#nullable enable
using Content.Client._KS14.Storage.Rustle;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared.Storage.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Storage.Rustle;

/// <summary>
///     Something put into a storage makes it squash on a client watching, unless the storage is set not to or the player
///         has turned the squish down to nothing. Whoever put it in is not told: their own client plays it as it predicts
///         the act.
/// </summary>
[TestFixture]
[TestOf(typeof(KsStorageRustleSystem))]
public sealed class KsStorageRustleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string RustleKey = KsStorageRustleSystem.AnimationKey;

    /// <summary>
    ///     How long to watch the client for the squash after something goes in.
    /// </summary>
    private const int RustleWatchTicks = 10;

    private readonly EntProtoId _storage = "KsTestRustlingStorage";
    private readonly EntProtoId _stillStorage = "KsTestStillStorage";
    private readonly EntProtoId _item = "KsTestRustleItem";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestRustlingStorage
  components:
  - type: Sprite
  - type: Storage
    maxItemSize: Small
    grid:
    - 0,0,3,3
  - type: ContainerContainer
    containers:
      storagebase: !type:Container

- type: entity
  parent: KsTestRustlingStorage
  id: KsTestStillStorage
  components:
  - type: KsStorageStill

- type: entity
  id: KsTestRustleItem
  components:
  - type: Item
    size: Tiny
";

    /// <summary>
    ///     A storage, and a player looking on, so the squash event (sent to the storage's PVS) reaches the client whatever
    ///         an earlier test left the pooled player attached to.
    /// </summary>
    private async Task<(EntityUid Storage, EntityUid Viewer, EntityCoordinates ItemCoordinates)> SetUp(EntProtoId storageProto)
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f);
        EntityUid storageUid = default;
        EntityUid viewerUid = default;

        await Server.WaitPost(() =>
        {
            viewerUid = SEntMan.SpawnAtPosition(null, new EntityCoordinates(testMap.Grid, 1.5f, 0.5f));
            SEntMan.EnsureComponent<EyeComponent>(viewerUid);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, viewerUid);

            storageUid = SEntMan.SpawnAtPosition(storageProto, coordinates);
        });
        await Pair.RunTicksSync(5);

        return (storageUid, viewerUid, coordinates);
    }

    private bool IsRustling(EntityUid storageUid)
    {
        return CEntMan.System<AnimationPlayerSystem>().HasRunningAnimation(ToClientUid(storageUid), RustleKey);
    }

    /// <summary>
    ///     Puts an item into a storage on the server, by the viewer or by nobody, and says whether the client then saw it
    ///         squash.
    /// </summary>
    private async Task<bool> InsertAndCheckRustle(EntProtoId storageProto, bool byViewer = false)
    {
        var (storageUid, viewerUid, coordinates) = await SetUp(storageProto);

        await Server.WaitPost(() =>
        {
            var itemUid = SEntMan.SpawnAtPosition(_item, coordinates);
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(storageUid, itemUid, out _, user: byViewer ? viewerUid : null),
                "the item did not go in");
        });

        // The squash comes to a watching client as a network event, which takes a few ticks to arrive, and lasts
        //     0.25 s, so watch for it tick by tick rather than look once
        var rustling = false;
        for (var tick = 0; tick < RustleWatchTicks && !rustling; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => rustling = IsRustling(storageUid));
        }

        return rustling;
    }

    [Test]
    public async Task InsertingSquashesTheStorage()
    {
        Assert.That(await InsertAndCheckRustle(_storage), "a watching client did not see the storage squash");
    }

    [Test]
    public async Task WhoeverInsertedIsNotTold()
    {
        Assert.That(await InsertAndCheckRustle(_storage, byViewer: true), Is.False,
            "the server told the one who put the item in, whose client plays the squash itself");
    }

    [Test]
    public async Task TheUsersOwnClientSquashesAtOnce()
    {
        var (storageUid, viewerUid, _) = await SetUp(_storage);

        await Client.WaitAssertion(() =>
        {
            CEntMan.System<KsStorageRustleSystem>().Rustle(ToClientUid(storageUid), ToClientUid(viewerUid));
            Assert.That(IsRustling(storageUid), "the client did not squash the storage it used");
        });
    }

    [Test]
    public async Task StorageSetNotToSquashStaysStill()
    {
        Assert.That(await InsertAndCheckRustle(_stillStorage), Is.False, "a storage set to keep still squashed");
    }

    [Test]
    public async Task SquishTurnedDownToNothingStaysStill()
    {
        await OverrideCVar(Side.Client, KsCCVars.StorageSquish, 0f);
        Assert.That(await InsertAndCheckRustle(_storage), Is.False, "the squish played with the setting at zero");
    }
}
