using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.CCVar;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.UserInterface;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Storage;

/// <summary>
///     What happens when a player opens more storage windows than the storage limit allows.
/// </summary>
/// <remarks>
///     Upstream refused the new window. This fork evicts the oldest one instead, so opening a container
///         always works.
///     The limit-of-one case is the one worth watching: upstream short-circuits it by closing every
///         storage UI before the eviction path runs, which is what made the replacement window lose the
///         old one's screen position.
/// </remarks>
[TestFixture]
[TestOf(typeof(SharedStorageSystem))]
public sealed class StorageWindowLimitTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestLimitedStorage
  name: test limited storage
  components:
  - type: ContainerContainer
  - type: Storage
    grid:
    - 0,0,3,3
  - type: UserInterface
    interfaces:
      enum.StorageUiKey.Key:
        type: StorageBoundUserInterface

- type: entity
  id: KsTestStorageActor
  name: test storage actor
  components:
  - type: ContainerContainer
  - type: UserInterface
";

    private const string StorageProto = "KsTestLimitedStorage";
    private const string ActorProto = "KsTestStorageActor";

    /// <summary>
    ///     Opens the given number of storages in order, and reports which of them are still open.
    /// </summary>
    private async Task<bool[]> OpenStorages(int count)
    {
        var server = Pair.Server;
        var entityManager = server.EntMan;

        var storageUids = new EntityUid[count];
        var stillOpen = new bool[count];
        var actorUid = EntityUid.Invalid;

        await server.WaitAssertion(() =>
        {
            var storageSystem = entityManager.System<SharedStorageSystem>();

            // The pooled session has no body of its own, and a storage window needs an actor to belong to.
            actorUid = entityManager.Spawn(ActorProto);
            server.PlayerMan.SetAttachedEntity(ServerSession!, actorUid);

            for (var index = 0; index < count; index++)
            {
                storageUids[index] = entityManager.Spawn(StorageProto);
                storageSystem.OpenStorageUI(storageUids[index], actorUid);
            }
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var userInterfaceSystem = entityManager.System<SharedUserInterfaceSystem>();

            for (var index = 0; index < count; index++)
            {
                stillOpen[index] = userInterfaceSystem.IsUiOpen(
                    storageUids[index],
                    StorageComponent.StorageUiKey.Key,
                    actorUid);
            }
        });

        return stillOpen;
    }

    /// <summary>
    ///     One body for every limit, as each opens its windows for a new actor.
    /// </summary>
    [Test]
    public async Task TestStorageLimitDecidesWhichWindowsStayOpen()
    {
        await AssertWindowsLeftOpen(2, [false, true, true], "past a limit of two, only the oldest window should be evicted");
        await AssertWindowsLeftOpen(1, [false, true], "at a limit of one, the new window should replace the previous one");
        await AssertWindowsLeftOpen(-1, [true, true, true], "a negative limit should evict no window");
        await AssertWindowsLeftOpen(0, [false, false], "a limit of zero should refuse every window");
    }

    private async Task AssertWindowsLeftOpen(int limit, bool[] expected, string message)
    {
        await OverrideCVar(Side.Server, CCVars.StorageLimit, limit);
        Assert.That(await OpenStorages(expected.Length), Is.EqualTo(expected), $"{message} (oldest first)");
    }
}
