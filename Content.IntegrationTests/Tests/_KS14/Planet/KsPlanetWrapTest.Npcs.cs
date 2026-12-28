#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.NPC;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;
using static Content.IntegrationTests.Tests._KS14.Vehicle.KsNpcVehicleTestPrototypes;

namespace Content.IntegrationTests.Tests._KS14.Planet;

/// <summary>
///     NPCs measure the short way round a planet, across its seam.
/// </summary>
public sealed partial class KsPlanetWrapTest
{
    [Test]
    public async Task NpcReckonsAHostileAcrossTheSeamAsNearAsItIs()
    {
        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, false);
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));
        var perceptionSystem = Server.System<NpcPerceptionSystem>();
        EntityUid observer = default, target = default;

        await Server.WaitPost(() =>
        {
            observer = SpawnAsleep(LonerMob, planet, Edge - 2.5f);
            target = SpawnAsleep(NanoTrasenMob, planet, -Edge + 2.5f);
        });
        await RunSecondsAsync(0.5f);

        await Server.WaitAssertion(() =>
        {
            perceptionSystem.UpdateNow(observer);
            Assert.That(perceptionSystem.IsVisible(observer, target), "precondition: seen, five tiles off");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(perceptionSystem.HasVisibleHostileWithin(observer, 6f), "it is within six tiles");
                Assert.That(perceptionSystem.HasVisibleHostileWithin(observer, 4f), Is.False, "and not within four");
            }

            Server.System<SharedTransformSystem>().SetCoordinates(target, new EntityCoordinates(planet, new Vector2(30.5f, 0.5f)));
            perceptionSystem.UpdateNow(observer);
            Assert.That(perceptionSystem.TryGetContact(observer, target, out var contact) && contact.State == NpcContactState.Lost, "precondition: lost");
            Assert.That(contact.LostDistance, Is.EqualTo(5f).Within(0.5f), "how far off it was lost");
        });
    }

    [Test]
    public async Task NpcCanShootAVehicleAcrossTheSeam()
    {
        var (planet, _, _) = await PlanetWithViewerAsync("KsTestWrapPlanet", new Vector2(0.5f, Edge - 4f));
        EntityUid shooter = default, vehicle = default;

        await Server.WaitPost(() =>
        {
            shooter = SpawnAsleep(LonerMob, planet, Edge - 2.5f);
            vehicle = SEntMan.SpawnEntity(FactionVehicle, new EntityCoordinates(planet, new Vector2(0.5f, -Edge + 3.5f)));
        });
        await RunSecondsAsync(0.5f);

        await Server.WaitAssertion(() =>
        {
            var lineOfFireSystem = Server.System<NpcLineOfFireSystem>();
            using var scope = Assert.EnterMultipleScope();
            Assert.That(lineOfFireSystem.HasLineOfFire(shooter, vehicle, 8f), "a line of fire to it, six tiles off");
            Assert.That(lineOfFireSystem.InSight(shooter, vehicle, 8f, lineOfFireSystem.IsMob), "in sight, six tiles off");
            Assert.That(lineOfFireSystem.HasLineOfFire(shooter, vehicle, 2f), Is.False, "not within two");
        });
    }

    private EntityUid SpawnAsleep(string prototype, EntityUid planet, float y)
    {
        var uid = SEntMan.SpawnEntity(prototype, new EntityCoordinates(planet, new Vector2(0.5f, y)));
        Server.System<NPCSystem>().SleepNPC(uid);
        return uid;
    }
}
