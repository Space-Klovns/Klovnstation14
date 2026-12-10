#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Chemistry.Components;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Projectiles;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     Syringe guns fire ordinary syringes. A fired syringe embeds, injects a dose at once and then drips while it stays
///         in; a thrown one doesn't, and a hardsuit stops the injection.
/// </summary>
[TestFixture]
[TestOf(typeof(SolutionInjectWhileEmbeddedComponent))]
public sealed class KsSyringeGunTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: reagent
  id: KsTestSyringeGunReagent
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
";

    private const string Reagent = "KsTestSyringeGunReagent";
    private static readonly EntProtoId MedicalGun = "KsWeaponMedicalSyringeGun";
    private static readonly EntProtoId TraitorGun = "LauncherSyringe";
    private static readonly EntProtoId SyringePrototype = "Syringe";
    /// <summary>What a test syringe was filled with: all it holds.</summary>
    private FixedPoint2 Loaded;

    private EntityUid SpawnLoadedSyringe(EntityCoordinates coordinates)
    {
        var syringe = SEntMan.SpawnEntity(SyringePrototype, coordinates);
        var solutions = Server.System<SharedSolutionContainerSystem>();
        Assert.That(solutions.TryGetSolution(syringe, SComp<SolutionInjectOnEmbedComponent>(syringe).Solution, out var solution, out _), Is.True);
        Loaded = solution!.Value.Comp.Solution.MaxVolume;
        Assert.That(solutions.TryAddReagent(solution.Value, Reagent, Loaded), Is.True);
        return syringe;
    }

    private FixedPoint2 SyringeVolume(EntityUid syringe)
    {
        Server.System<SharedSolutionContainerSystem>().TryGetSolution(syringe, SComp<SolutionInjectOnEmbedComponent>(syringe).Solution, out _, out var solution);
        return solution!.GetTotalPrototypeQuantity(Reagent);
    }

    /// <summary>What reached the patient, wherever metabolism has moved it on to since.</summary>
    private FixedPoint2 InPatient(EntityUid patient)
    {
        var bloodstream = SComp<BloodstreamComponent>(patient);
        var solutions = Server.System<SharedSolutionContainerSystem>();
        var total = FixedPoint2.Zero;
        foreach (var name in new[] { bloodstream.BloodSolutionName, bloodstream.MetabolitesSolutionName })
        {
            if (solutions.TryGetSolution(patient, name, out _, out var solution))
                total += solution.GetTotalPrototypeQuantity(Reagent);
        }
        return total;
    }

    /// <summary>Fires a loaded medical gun at a patient three tiles away and waits until the syringe embeds or flies past.</summary>
    private async Task<(EntityUid Patient, EntityUid Syringe)> FireAtPatient(bool hardsuit)
    {
        var map = await Pair.CreateTestMap();
        EntityUid patient = default;
        EntityUid syringe = default;

        await Server.WaitPost(() =>
        {
            patient = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid.Owner, 3.5f, 0.5f));
            if (hardsuit)
            {
                var suit = SEntMan.SpawnEntity("ClothingOuterHardsuitEngineering", map.GridCoords);
                Assert.That(Server.System<InventorySystem>().TryEquip(patient, suit, "outerClothing", silent: true, force: true), Is.True);
            }

            var gunUid = SEntMan.SpawnEntity(MedicalGun, new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            syringe = SpawnLoadedSyringe(map.GridCoords);
            Assert.That(Server.System<SharedStorageSystem>().Insert(gunUid, syringe, out _, playSound: false), Is.True);

            var gun = new Entity<GunComponent>(gunUid, SComp<GunComponent>(gunUid));
            Assert.That(Server.System<SharedGunSystem>().AttemptShoot(gunUid, gun, SEntMan.GetComponent<TransformComponent>(patient).Coordinates, patient), Is.True);
        });

        for (var i = 0; i < 120 && SComp<EmbeddableProjectileComponent>(syringe).EmbeddedIntoUid == null; i++)
        {
            await Pair.RunTicksSync(1);
        }

        return (patient, syringe);
    }

    [Test]
    public async Task FiredSyringeInjectsOnEmbedThenDrips()
    {
        var (patient, syringe) = await FireAtPatient(hardsuit: false);
        var onEmbed = FixedPoint2.Zero;
        var drip = default(SolutionInjectWhileEmbeddedComponent)!;

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<EmbeddableProjectileComponent>(syringe).EmbeddedIntoUid, Is.EqualTo(patient), "The fired syringe never embedded.");
            onEmbed = SComp<SolutionInjectOnEmbedComponent>(syringe).TransferAmount;
            drip = SComp<SolutionInjectWhileEmbeddedComponent>(syringe);

            // The drip may have run once on the embedding tick, depending on where its timer stood.
            var injected = Loaded - SyringeVolume(syringe);
            Assert.That(injected, Is.GreaterThanOrEqualTo(onEmbed).And.LessThanOrEqualTo(onEmbed + drip.TransferAmount),
                "Embedding must inject its dose at once.");
            Assert.That(InPatient(patient), Is.EqualTo(injected), "Everything the syringe lost must reach the patient.");
        });

        // Three drip intervals, give or take one for where the timer stood.
        const int intervals = 3;
        var tickRate = Server.ResolveDependency<IGameTiming>().TickRate;
        await Pair.RunTicksSync((int)(intervals * drip.UpdateInterval.TotalSeconds * tickRate));

        await Server.WaitAssertion(() =>
        {
            var injected = Loaded - SyringeVolume(syringe);
            Assert.That(injected, Is.GreaterThanOrEqualTo(onEmbed + drip.TransferAmount * (intervals - 1))
                .And.LessThanOrEqualTo(onEmbed + drip.TransferAmount * (intervals + 1)),
                "An embedded syringe must keep injecting at its drip rate.");
            // The body has metabolised some of it away by now, but the drip must have added to the first dose.
            Assert.That(InPatient(patient), Is.GreaterThan(onEmbed), "The drip must reach the patient.");
        });
    }

    [Test]
    public async Task HardsuitStopsTheInjection()
    {
        var (patient, syringe) = await FireAtPatient(hardsuit: true);
        await Pair.RunTicksSync(3 * Server.ResolveDependency<IGameTiming>().TickRate);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SyringeVolume(syringe), Is.EqualTo(Loaded), "A hardsuit must stop the syringe injecting.");
            Assert.That(InPatient(patient), Is.EqualTo(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task ThrownSyringeDoesNotEmbed()
    {
        var map = await Pair.CreateTestMap();
        EntityUid patient = default;
        EntityUid syringe = default;

        await Server.WaitPost(() =>
        {
            patient = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid.Owner, 3.5f, 0.5f));
            syringe = SpawnLoadedSyringe(new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            Server.System<ThrowingSystem>().TryThrow(syringe, SEntMan.GetComponent<TransformComponent>(patient).Coordinates, baseThrowSpeed: 15f);
        });

        await Pair.RunTicksSync(2 * Server.ResolveDependency<IGameTiming>().TickRate);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<EmbeddableProjectileComponent>(syringe).EmbeddedIntoUid, Is.Null, "Only a fired syringe may embed.");
            Assert.That(SyringeVolume(syringe), Is.EqualTo(Loaded));
            Assert.That(InPatient(patient), Is.EqualTo(FixedPoint2.Zero));
        });
    }

    [Test]
    public async Task GunsHoldOneOrdinarySyringe()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var storage = Server.System<SharedStorageSystem>();
            foreach (var gunPrototype in new[] { MedicalGun, TraitorGun })
            {
                var gun = SEntMan.SpawnEntity(gunPrototype, map.GridCoords);
                var bluespace = SEntMan.SpawnEntity("SyringeBluespace", map.GridCoords);
                Assert.That(storage.CanInsert(gun, bluespace, out _), Is.False, $"{gunPrototype} must not take a bluespace syringe.");

                Assert.That(storage.Insert(gun, SEntMan.SpawnEntity(SyringePrototype, map.GridCoords), out _, playSound: false), Is.True,
                    $"{gunPrototype} must take an ordinary syringe.");
                Assert.That(storage.CanInsert(gun, SEntMan.SpawnEntity(SyringePrototype, map.GridCoords), out _), Is.False,
                    $"{gunPrototype} must hold one syringe.");
            }
        });
    }
}
