#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.EntityTable;
using Content.Shared.EntityTable.EntitySelectors;
using Content.Shared.Item;
using Content.Shared.Lathe;
using Content.Shared.Silicons.Borgs;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Medical;

/// <summary>
///     The surgery tool changes to upstream prototypes are partials (<c>_KS14/Entities/**/Partials/</c>). Each case
///         checks the change and that the prototype kept upstream's data: a partial that stopped applying, or that
///         replaced the prototype, would otherwise look the same.
/// </summary>
public sealed class KsSurgeryToolPartialTest : GameTest
{
    private static readonly EntProtoId Hemostat = "Hemostat";
    private static readonly EntProtoId Cautery = "Cautery";
    private static readonly EntProtoId Scalpel = "Scalpel";
    private static readonly EntProtoId ScalpelAdvanced = "ScalpelAdvanced";
    private static readonly EntProtoId SawAdvanced = "SawAdvanced";
    private static readonly EntProtoId MedicalTechFab = "MedicalTechFab";
    private static readonly EntProtoId SurgeryModule = "KsBorgModuleSurgery";
    private static readonly EntProtoId RescueModule = "BorgModuleRescue";
    private static readonly ProtoId<BorgTypePrototype> MedicalBorg = "medical";
    private static readonly ProtoId<EntityTablePrototype> RareTreasure = "SalvageTreasureRare";
    private static readonly ProtoId<EntityTablePrototype> AlienTools = "KsSalvageAlienSurgeryTools";
    private static readonly ProtoId<EntityTablePrototype> RareRings = "RingTableRare";
    private static readonly ProtoId<ToolQualityPrototype> Clamping = "Clamping";
    private static readonly ProtoId<ToolQualityPrototype> Cauterisation = "Cauterisation";
    private static readonly ProtoId<ToolQualityPrototype> Sawing = "Sawing";

    private T Comp<T>(EntProtoId id) where T : IComponent, new()
    {
        Assert.That(Server.ProtoMan.Index(id).TryComp(out T? component, Server.ResolveDependency<IComponentFactory>()), Is.True,
            $"{id} should have a {typeof(T).Name}");
        return component!;
    }

    [Test]
    public async Task SurgicalToolsKeepUpstreamData()
    {
        await Server.WaitAssertion(() =>
        {
            var hemostat = Comp<ToolComponent>(Hemostat);
            Assert.That(hemostat.Qualities, Does.Contain(Clamping), "the hemostat clamps");
            Assert.That(Comp<ItemComponent>(Hemostat).HeldPrefix, Is.EqualTo("hemostat"), "and is still upstream's hemostat");

            var cautery = Comp<ToolComponent>(Cautery);
            Assert.That(cautery.KsSoundOnStart, Is.True);
            Assert.That(cautery.UseSound, Is.TypeOf<SoundPathSpecifier>(), "the cautery's start sound replaces the collection");
            Assert.That(cautery.Qualities, Does.Contain(Cauterisation));
            Assert.That(Server.ProtoMan.Index(Cautery).HasComp<MeleeWeaponComponent>(Server.ResolveDependency<IComponentFactory>()), Is.True);

            var scalpel = Comp<ToolComponent>(Scalpel);
            Assert.That(scalpel.KsSoundOnStart, Is.True);
            Assert.That(scalpel.UseSound, Is.Not.Null);

            Assert.That(Comp<ToolComponent>(ScalpelAdvanced).SpeedModifier, Is.GreaterThan(1.5f), "syndicate scalpels are tier 2");
            Assert.That(Comp<ToolComponent>(ScalpelAdvanced).KsSoundOnStart, Is.True, "inherited from the scalpel");

            var saw = Comp<ToolComponent>(SawAdvanced);
            Assert.That(saw.KsSoundOnStart, Is.True, "inherited from the saw");
            Assert.That(saw.Qualities, Does.Contain(Sawing));
        });
    }

    [Test]
    public async Task SurgeryContentIsReachable()
    {
        await Server.WaitAssertion(() =>
        {
            var lathe = Comp<LatheComponent>(MedicalTechFab);
            Assert.That(lathe.DynamicPacks.Select(pack => pack.Id), Does.Contain("KsAdvancedSurgery"));
            Assert.That(lathe.DynamicPacks.Select(pack => pack.Id), Does.Contain("Chemistry"), "upstream's packs stay");

            var borgType = Server.ProtoMan.Index(MedicalBorg);
            Assert.That(borgType.DefaultModules, Does.Contain(SurgeryModule));
            Assert.That(borgType.DefaultModules, Does.Contain(RescueModule), "upstream's modules stay");

            var table = Server.ProtoMan.Index(RareTreasure).Table;
            Assert.That(table, Is.TypeOf<GroupSelector>());
            var nestedTables = ((GroupSelector)table).Children.OfType<NestedSelector>().ToList();
            Assert.That(nestedTables.Select(selector => selector.TableId), Does.Contain(AlienTools));
            Assert.That(nestedTables.Select(selector => selector.TableId), Does.Contain(RareRings), "upstream's treasure stays");
        });
    }
}
