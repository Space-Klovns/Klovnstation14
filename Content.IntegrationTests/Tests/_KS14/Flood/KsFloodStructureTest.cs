using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Biomass;
using Robust.Shared.Map;
using Content.Shared.Doors;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.RCD.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodBiomassSystem))]
public sealed class KsFloodStructureTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly EntProtoId Door = "KsFloodDoor";

    [Test]
    public async Task NoLivingStructureCanBeDeconstructedByAnRcd()
    {
        await Server.WaitAssertion(() =>
        {
            var structures = 0;
            foreach (var prototype in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract || !prototype.TryGetComponent<KsFloodBiomassComponent>(out _, SEntMan.ComponentFactory))
                    continue;

                structures++;
                Assert.That(prototype.TryGetComponent<RCDDeconstructableComponent>(out var rcd, SEntMan.ComponentFactory) &&
                            rcd.Deconstructable,
                    Is.False,
                    $"An RCD can remove {prototype.ID}");
            }

            Assert.That(structures, Is.GreaterThan(0));
        });
    }

    [Test]
    public async Task OnlyFloodCanOpenLivingDoors()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var door = SSpawnAtPosition(Door, center);
            var denied = new BeforeDoorOpenedEvent { User = SSpawnAtPosition(Human, center) };
            SEntMan.EventBus.RaiseLocalEvent(door, denied);
            Assert.That(denied.Cancelled, Is.True);
            var allowed = new BeforeDoorOpenedEvent { User = SSpawnAtPosition(Combat, center) };
            SEntMan.EventBus.RaiseLocalEvent(door, allowed);
            Assert.That(allowed.Cancelled, Is.False);
        });
    }
}
