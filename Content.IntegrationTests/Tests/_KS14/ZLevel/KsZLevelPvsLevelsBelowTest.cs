#nullable enable
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.ZLevel;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

/// <summary>
///     A player is sent as many z-levels below them as <see cref="KsCCVars.ZLevelPvsLevelsBelow"/> says, and no more.
/// </summary>
/// <remarks>
///     Every pooled pair runs with net.pvs off, which sends every entity to every client, so these turn it back on:
///         without that they would pass whatever the code did.
/// </remarks>
public sealed class KsZLevelPvsLevelsBelowTest : KsZLevelTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    /// <summary>
    ///     Puts the player on the top of a stack of three, and returns where the two z-levels under them are straight below,
    ///         so that being out of range is not why something there does not arrive.
    /// </summary>
    private async Task<(MapCoordinates OneBelow, MapCoordinates TwoBelow)> SetUpAsync()
    {
        var stack = await CreateStack();
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();

        var session = Pair.Player;
        Assert.That(session, Is.Not.Null, "this test needs a connected session for anything to replicate to");

        var oneBelow = MapCoordinates.Nullspace;
        var twoBelow = MapCoordinates.Nullspace;

        await server.WaitPost(() =>
        {
            var bottomMapUid = entManager.System<SharedMapSystem>().CreateMap(out var bottomMapId);
            entManager.EnsureComponent<KsZLevelComponent>(bottomMapUid);
            entManager.System<KsZLevelSystem>().AddZLevelDirectlyUnder(stack.LowerMapUid, bottomMapUid);

            var viewerUid = entManager.SpawnEntity(null, stack.SupportedCoords);
            server.PlayerMan.SetAttachedEntity(session, viewerUid);

            oneBelow = entManager.System<SharedTransformSystem>().ToMapCoordinates(stack.UnderFloorCoords);
            twoBelow = new MapCoordinates(0.5f, 0.5f, bottomMapId);
        });

        return (oneBelow, twoBelow);
    }

    /// <summary>
    ///     As many z-levels below the player are sent as the cvar asks for, and no more.
    /// </summary>
    /// <remarks>
    ///     New entities at every step: a client knows an entity it was ever sent for good, so one from an earlier step
    ///         would seem to arrive whatever the code did.
    /// </remarks>
    [Test]
    public async Task TestAsManyLevelsBelowAreSentAsAskedFor()
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        await OverrideCVar(Side.Server, KsCCVars.ZLevelPvsLevelsBelow, 0);

        var (oneBelowCoordinates, twoBelowCoordinates) = await SetUpAsync();
        var clientEntManager = Pair.Client.ResolveDependency<IEntityManager>();

        for (var levelsBelow = 0; levelsBelow <= 2; levelsBelow++)
        {
            await OverrideCVar(Side.Server, KsCCVars.ZLevelPvsLevelsBelow, levelsBelow);

            // The PVS sweep runs on its own interval rather than every tick. Until it has, the last step's setting still
            //      sends what is put down.
            await Pair.RunTicksSync(30);

            var oneBelow = NetEntity.Invalid;
            var twoBelow = NetEntity.Invalid;
            await Pair.Server.WaitPost(() =>
            {
                oneBelow = SEntMan.GetNetEntity(SEntMan.SpawnEntity(null, oneBelowCoordinates));
                twoBelow = SEntMan.GetNetEntity(SEntMan.SpawnEntity(null, twoBelowCoordinates));
            });

            await Pair.RunTicksSync(30);

            await Pair.Client.WaitAssertion(() =>
            {
                Assert.That(clientEntManager.TryGetEntity(oneBelow, out _), Is.EqualTo(levelsBelow >= 1),
                    $"with {levelsBelow} levels sent below, whether an entity on the z-level directly below the player reached the client");
                Assert.That(clientEntManager.TryGetEntity(twoBelow, out _), Is.EqualTo(levelsBelow >= 2),
                    $"with {levelsBelow} levels sent below, whether an entity two z-levels down reached the client");
            });
        }
    }
}
