#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Anchorless.Systems;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Shared._KS14.Anchorless.Components;
using Content.Shared.Ghost;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Anchorless;

/// <summary>
///     Converting the dead makes them Anchorless, alive and played by whoever they were.
/// </summary>
[TestFixture]
[TestOf(typeof(AnchorlessConversionSystem))]
public sealed class KsAnchorlessConversionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";

    [Test]
    public async Task SomeoneWatchingTheirBodyAsAGhostIsBroughtBackIntoIt()
    {
        var testMap = await Pair.CreateTestMap();
        var mindSystem = SEntMan.System<MindSystem>();
        var converter = EntityUid.Invalid;
        var victim = EntityUid.Invalid;
        var mind = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            converter = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            SEntMan.EnsureComponent<KsAnchorlessAntagComponent>(converter).ConversionDuration = TimeSpan.FromSeconds(0.5);
            victim = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            mind = mindSystem.CreateMind(ServerSession!.UserId).Owner;
            mindSystem.TransferTo(mind, victim);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            SEntMan.System<MobStateSystem>().ChangeMobState(victim, MobState.Dead);
            Assert.That(SEntMan.System<GhostSystem>().OnGhostAttempt(mind, canReturnGlobal: true), "precondition: the dead may ghost");
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<GhostComponent>(ServerSession!.AttachedEntity), "precondition: the player is a ghost");
            SEntMan.EventBus.RaiseLocalEvent(converter, new AnchorlessConvertActionEvent { Performer = converter, Target = victim });
        });

        var mobStateSystem = SEntMan.System<MobStateSystem>();
        await PoolManager.WaitUntil(Server, () => mobStateSystem.IsAlive(victim), maxTicks: 600);
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(SEntMan.HasComponent<KsAnchorlessAntagComponent>(victim), "the converted body should be Anchorless");
                Assert.That(SEntMan.System<SharedRoleSystem>().MindHasRole<AnchorlessRoleComponent>(mind), "and its player should have the role");
                Assert.That(ServerSession!.AttachedEntity, Is.EqualTo(victim), "and be back in it");
            }
        });
    }
}
