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
            storageUid = SEntMan.SpawnAtPosition(storageProto, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
        });
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() =>
        {
            var itemUid = SEntMan.SpawnAtPosition(_item, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(storageUid, itemUid, out _), "the item did not go in");
        });
        await Pair.RunTicksSync(2);

        var rustling = false;
        await Client.WaitPost(() =>
        {
            rustling = CEntMan.System<AnimationPlayerSystem>().HasRunningAnimation(ToClientUid(storageUid), RustleKey);
        });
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
