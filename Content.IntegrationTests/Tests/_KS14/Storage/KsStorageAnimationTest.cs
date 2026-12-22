#nullable enable
using Content.Client._Battlefield14.Storage;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared.Storage.EntitySystems;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Storage;

/// <summary>
///     Something put into a storage makes it squash on a client watching, unless the storage is set not to or the player
///         has turned the squish down to nothing (Battlefield14's storage rustle, with Klovnstation's setting).
/// </summary>
[TestFixture]
[TestOf(typeof(StorageAnimationSystem))]
public sealed class KsStorageAnimationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string RustleKey = "storage-rustle";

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
  parent: ClothingBackpack
  id: KsTestRustlingStorage

- type: entity
  parent: ClothingBackpack
  id: KsTestStillStorage
  components:
  - type: Storage
    animated: false

- type: entity
  parent: BaseItem
  id: KsTestRustleItem
";

    private async Task<bool> InsertAndCheckRustle(EntProtoId storageProto)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid storageUid = default;

        await Server.WaitPost(() =>
        {
            // A player looking on, so the squash event (sent to the storage's PVS) reaches the client whatever an
            //     earlier test left the pooled player attached to
            var viewerUid = SEntMan.SpawnAtPosition(null, new EntityCoordinates(testMap.Grid, 1.5f, 0.5f));
            SEntMan.EnsureComponent<EyeComponent>(viewerUid);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, viewerUid);

            storageUid = SEntMan.SpawnAtPosition(storageProto, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
        });
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() =>
        {
            var itemUid = SEntMan.SpawnAtPosition(_item, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(storageUid, itemUid, out _), "the item did not go in");
        });
        // The squash comes to a watching client as a network event, which takes a few ticks to arrive, and lasts
        //     0.25 s, so watch for it tick by tick rather than look once
        var rustling = false;
        for (var tick = 0; tick < RustleWatchTicks && !rustling; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                rustling = CEntMan.System<AnimationPlayerSystem>().HasRunningAnimation(ToClientUid(storageUid), RustleKey);
            });
        }
        return rustling;
    }

    [Test]
    public async Task InsertingSquashesTheStorage()
    {
        Assert.That(await InsertAndCheckRustle(_storage), "a watching client did not see the storage squash");
    }

    [Test]
    public async Task StorageSetNotToSquashStaysStill()
    {
        Assert.That(await InsertAndCheckRustle(_stillStorage), Is.False, "a storage with animated: false squashed");
    }

    [Test]
    public async Task SquishTurnedDownToNothingStaysStill()
    {
        await OverrideCVar(Side.Client, KsCCVars.StorageSquish, 0f);
        Assert.That(await InsertAndCheckRustle(_storage), Is.False, "the squish played with the setting at zero");
    }
}
