#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Gravity;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared.Body;
using Content.Shared.Gravity;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Standing;

/// <summary>
///     Regaining gravity puts a mob that can't stand back down, but only the server's state may do so while the client is
///         resetting its predictions. Adding the knockdown then breaks the reset.
/// </summary>
[TestOf(typeof(StandingStateSystem))]
public sealed class KsWeightlessKnockdownPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";

    [Test]
    public async Task ALeglessMobPredictedOffItsGridIsPutBack()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.System<GravitySystem>().EnableGravity(testMap.Grid);
            mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);

            var legUids = SEntMan.GetComponent<BodyComponent>(mobUid).PresentOrganCategories
                .Where(pair => OrganSearchSystem.GetPartType(pair.Key) == BodyPartType.Leg)
                .Select(pair => pair.Value.Owner)
                .ToArray();
            foreach (var legUid in legUids)
                SEntMan.System<DismembermentSystem>().DismemberPart(mobUid, legUid);

            // As when it has only just lost them.
            SEntMan.RemoveComponent<KnockedDownComponent>(mobUid);
        });
        await Pair.RunTicksSync(5);

        var clientMobUid = Pair.ToClientUid(mobUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<KnockedDownComponent>(clientMobUid), Is.False, "precondition: it isn't knocked down yet");
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            var mapUid = CEntMan.GetComponent<TransformComponent>(clientMobUid).MapUid!.Value;
            transformSystem.SetCoordinates(clientMobUid, new EntityCoordinates(mapUid, 20f, 20f));
            Assert.That(CEntMan.GetComponent<GravityAffectedComponent>(clientMobUid).Weightless, "precondition: it is predicted to be weightless");
        });

        // The reset puts it back on the grid. An error in it fails the test.
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<TransformComponent>(clientMobUid).GridUid, Is.Not.Null, "it should be back on the grid"));
    }
}
