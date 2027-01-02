#nullable enable
using System.Threading.Tasks;
using Content.Server._KS14.Hallucinations;
using Content.Shared._KS14.Hallucinations;
using Content.Shared.Station.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     The ways a body becomes a victim of a hallucination zone, and stops being one.
/// </summary>
[TestFixture]
[TestOf(typeof(KsHallucinationVictimSystem))]
public sealed class KsHallucinationVictimTest : KsHallucinationTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = true };

    [Test]
    public async Task StartsWhenAPlayerArrives()
    {
        await SetUpMapsAsync();
        var player = await SpawnAsync(At(Outside), ServerSession);
        await AssertVictimAsync(player, false, "outside any zone");

        await MoveAsync(player, At(Zone));
        await AssertVictimAsync(player, true, "teleported into the zone");

        await MoveAsync(player, At(Outside));
        await AssertVictimAsync(player, false, "teleported out of the zone");
    }

    [Test]
    public async Task StartsOnAttachingToABodyAlreadyThere()
    {
        await SetUpMapsAsync();
        var body = await SpawnAsync(At(Zone));
        await AssertVictimAsync(body, false, "a body with no player");

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, body));
        await Pair.RunTicksSync(3);
        await AssertVictimAsync(body, true, "a player attached to a body already in the zone");
    }

    [Test]
    public async Task StartsWhenTheZoneAppearsAroundAPlayerAndEndsWhenItGoes()
    {
        await SetUpMapsAsync(zoned: false);
        var player = await SpawnAsync(At(Zone), ServerSession);
        await AssertVictimAsync(player, false, "no zone yet");

        await AddZoneAsync();
        await AssertVictimAsync(player, true, "the map became a zone around them");

        await Server.WaitPost(() => SEntMan.RemoveComponent<KsHallucinationZoneComponent>(Zone.MapUid));
        await Pair.RunTicksSync(3);
        await AssertVictimAsync(player, false, "the zone component was removed");
    }

    [Test]
    public async Task ZoneMapDeletionLeavesNoVictim()
    {
        await SetUpMapsAsync();
        await SpawnAsync(At(Zone), ServerSession);

        await Server.WaitPost(() => SEntMan.DeleteEntity(Zone.MapUid));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() => Assert.That(SEntMan.Count<KsHallucinationVictimComponent>(), Is.Zero));
    }

    [Test]
    public async Task FollowsAPlayerInsideAMovedContainer()
    {
        await SetUpMapsAsync();
        var locker = await SpawnAsync(At(Outside), prototype: "KsHallucinationTestLocker");
        var player = await SpawnAsync(At(Outside), ServerSession);
        await Server.WaitAssertion(() =>
        {
            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.That(containers.Insert(player, containers.GetContainer(locker, "test")), Is.True);
        });
        // So that putting them inside is settled before the container moves.
        await Pair.RunTicksSync(3);

        await MoveAsync(locker, At(Zone));
        await AssertVictimAsync(player, true, "carried into the zone inside a container");

        await MoveAsync(locker, At(Outside));
        await AssertVictimAsync(player, false, "carried out of the zone inside a container");
    }

    /// <summary>
    ///     Station trackers add and remove the same metadata flag that reports map changes.
    /// </summary>
    [Test]
    public async Task AnotherHolderDroppingTheFlagDoesNotHideAPlayerEntering()
    {
        await SetUpMapsAsync();
        var player = await SpawnAsync(At(Outside), ServerSession);
        await BorrowFlagAsync(player);

        await MoveAsync(player, At(Zone));
        await AssertVictimAsync(player, true, "entered after another holder dropped the flag");
    }

    [Test]
    public async Task AnotherHolderDroppingTheFlagDoesNotHideADetachedBodyLeaving()
    {
        await SetUpMapsAsync();
        var body = await SpawnAsync(At(Zone), ServerSession);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, null));
        await BorrowFlagAsync(body);

        await MoveAsync(body, At(Outside));
        await AssertVictimAsync(body, false, "left after another holder dropped the flag");
    }

    private async Task BorrowFlagAsync(EntityUid uid)
    {
        await Server.WaitPost(() => SEntMan.AddComponent<StationTrackerComponent>(uid));
        await Pair.RunTicksSync(1);
        await Server.WaitPost(() => SEntMan.RemoveComponent<StationTrackerComponent>(uid));
        await Pair.RunTicksSync(1);
    }

    [Test]
    public async Task AGhostNeverBecomesAVictim()
    {
        await SetUpMapsAsync();
        var ghost = await SpawnAsync(At(Zone), ServerSession, "MobObserver");
        await AssertVictimAsync(ghost, false, "a ghost attached in the zone");

        await MoveAsync(ghost, At(Outside));
        await MoveAsync(ghost, At(Zone));
        await AssertVictimAsync(ghost, false, "a ghost teleporting into the zone");
    }
}
