#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Labels;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.EntityTable;
using Content.Shared.Lathe.Prototypes;
using Content.Shared.Nutrition.Prototypes;
using Content.Shared.Research.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     The medical content added to upstream prototypes through partials: each has what the partial adds, and what
///         upstream gave it. A partial that stopped applying looks exactly like the unmodified prototype.
/// </summary>
[TestFixture]
public sealed class KsMedicalContentPartialsTest : GameTest
{
    private static readonly EntProtoId ChemMasterPrototype = "ChemMaster";
    private static readonly EntProtoId JugPrototype = "Jug";
    private static readonly EntProtoId JugWaterPrototype = "JugWater";
    private static readonly ProtoId<EdiblePrototype> PillEdible = "Pill";
    private static readonly ProtoId<LatheRecipePackPrototype> ChemistryPack = "Chemistry";
    private static readonly ProtoId<LatheRecipePrototype> MedicalSyringeGunRecipe = "KsMedicalSyringeGun";
    // instance fields: these recipes are gone, and the YAML linter validates only static ids
    private readonly ProtoId<LatheRecipePrototype> _removedLauncherRecipe = "LauncherSyringe";
    private readonly ProtoId<LatheRecipePrototype> _removedMiniSyringeRecipe = "MiniSyringe";
    private static readonly ProtoId<LatheRecipePrototype> UpstreamChemistryRecipe = "SyringeBluespace";
    private static readonly ProtoId<EntityTablePrototype> ChemistLocker = "LockerFillChemistry";
    private static readonly ProtoId<EntityTablePrototype> ChiefMedicalOfficerLocker = "LockerFillChiefMedicalOfficerNoHardsuit";
    private static readonly EntProtoId MedicalSyringeGun = "KsWeaponMedicalSyringeGun";
    private static readonly EntProtoId PaxBox = "KsBoxPax";
    private static readonly EntProtoId UpstreamChemistLockerItem = "ChemBag";
    private static readonly EntProtoId UpstreamChiefMedicalOfficerLockerItem = "Hypospray";

    [Test]
    public async Task ChemMasterRelabelsItsInputSlot()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            var machine = SProtoMan.Index(ChemMasterPrototype);

            Assert.That(machine.TryGetComponent<KsSlotLabelerComponent>(out var labeler, factory), Is.True, "The ChemMaster must relabel.");
            Assert.That(labeler!.Slot, Is.EqualTo(SharedChemMaster.InputSlotName));
            Assert.That(machine.TryGetComponent<ItemSlotsComponent>(out var slots, factory), Is.True);
            Assert.That(slots!.Slots, Does.ContainKey(SharedChemMaster.InputSlotName), "Upstream's slots must be kept.");
        });
    }

    [Test]
    public async Task JugsFitTheChemMasterLikeBeakers()
    {
        await Server.WaitAssertion(() =>
        {
            var factory = SEntMan.ComponentFactory;
            foreach (var jug in new[] { JugPrototype, JugWaterPrototype })
            {
                Assert.That(SProtoMan.Index(jug).TryGetComponent<FitsInDispenserComponent>(out _, factory), Is.True, $"{jug} must fit the ChemMaster.");
            }

            Assert.That(SProtoMan.Index(JugPrototype).TryGetComponent<ExaminableSolutionComponent>(out _, factory), Is.True, "Upstream's jug components must be kept.");
        });
    }

    [Test]
    public void PillsGoToThePillStomach()
    {
        foreach (var protoMan in new[] { SProtoMan, CProtoMan })
        {
            Assert.That(protoMan.Index(PillEdible).KsStomachSolution, Is.EqualTo(StomachSystem.KsPillSolutionName));
            Assert.That((string) protoMan.Index(PillEdible).VerbName, Is.Not.Empty, "Upstream's edible data must be kept.");
        }
    }

    [Test]
    public async Task ChemistryPackMakesTheMedicalSyringeGun()
    {
        await Server.WaitAssertion(() =>
        {
            var recipes = SProtoMan.Index(ChemistryPack).Recipes;
            Assert.That(recipes, Does.Contain(MedicalSyringeGunRecipe));
            Assert.That(recipes, Does.Not.Contain(_removedLauncherRecipe));
            Assert.That(recipes, Does.Not.Contain(_removedMiniSyringeRecipe));
            Assert.That(recipes, Does.Contain(UpstreamChemistryRecipe), "Upstream's recipes must be kept.");
        });
    }

    [Test]
    public async Task MedicalLockersHoldTheSyringeGun()
    {
        await Server.WaitAssertion(() =>
        {
            var tables = Server.System<EntityTableSystem>();

            var chemist = tables.GetSpawns(SProtoMan.Index(ChemistLocker)).ToList();
            Assert.That(chemist, Does.Contain(MedicalSyringeGun));
            Assert.That(chemist, Does.Contain(UpstreamChemistLockerItem), "Upstream's locker items must be kept.");

            var chief = tables.GetSpawns(SProtoMan.Index(ChiefMedicalOfficerLocker)).ToList();
            Assert.That(chief, Does.Contain(MedicalSyringeGun));
            Assert.That(chief, Does.Contain(PaxBox));
            Assert.That(chief, Does.Contain(UpstreamChiefMedicalOfficerLockerItem), "Upstream's locker items must be kept.");
        });
    }
}
