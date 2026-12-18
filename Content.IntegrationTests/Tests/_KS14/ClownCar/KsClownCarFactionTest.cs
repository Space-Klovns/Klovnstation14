#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server._KS14.Vehicle.Factions;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car takes its driver's NPC factions while they drive and drops them when the driver leaves or dies.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
[TestOf(typeof(KsVehicleOperatorFactionsSystem))]
public sealed class KsClownCarFactionTest : KsClownCarTestBase
{
    private static readonly ProtoId<NpcFactionPrototype> NanoTrasenFaction = "NanoTrasen";

    [Test]
    public async Task CarInheritsDriverFactionAndResetsOnExitAndDeath()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsVehicleOperatorFactionsComponent>(scene.Car), Is.True,
                "precondition: the car has KsVehicleOperatorFactions");
            Assert.That(Factions(scene.Car), Is.Empty, "precondition: the parked car has no factions");
            var factionSystem = SEntMan.System<NpcFactionSystem>();
            factionSystem.ClearFactions(driver, dirty: false);
            factionSystem.AddFaction(driver, NanoTrasenFaction);
        });

        await EnterAsDriverAsync(scene, driver);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.EqualTo(driver), "precondition: the driver self-entered");
            Assert.That(Factions(scene.Car), Is.EqualTo(new[] { NanoTrasenFaction.Id }),
                "the car inherits the driver's factions when they enter");
        });

        await Server.WaitPost(() =>
            SEntMan.System<KsClownCarSystem>().CompleteExit((scene.Car, scene.Comp), driver));
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.Null, "precondition: the driver exited");
            Assert.That(Factions(scene.Car), Is.Empty, "the car resets to its own/empty factions after the driver exits");
        });

        await EnterAsDriverAsync(scene, driver);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Factions(scene.Car), Is.EqualTo(new[] { NanoTrasenFaction.Id }),
                "the car inherits the driver's factions again when they re-enter");
            SEntMan.System<MobStateSystem>().ChangeMobState(driver, MobState.Dead);
        });
        await RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.Null, "the dead driver was ejected");
            Assert.That(Factions(scene.Car), Is.Empty, "the car resets to its own/empty factions after the driver dies");
        });
    }

    private string[] Factions(EntityUid uid)
    {
        return SEntMan.TryGetComponent<NpcFactionMemberComponent>(uid, out var member)
            ? member.Factions.Select(faction => faction.Id).OrderBy(id => id).ToArray()
            : [];
    }
}
