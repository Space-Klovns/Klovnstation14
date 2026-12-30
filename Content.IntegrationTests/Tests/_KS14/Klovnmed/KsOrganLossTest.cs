#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Construction.Completions;
using Content.Server._KS14.Klovnmed.SurgicalWounds;
using Content.Shared._KS14.Klovnmed;
using Content.Shared._KS14.Klovnmed.Dismemberment;
using Content.Shared._KS14.Klovnmed.RemoveRandomOrgan;
using Content.Shared._KS14.Klovnmed.RequiresOrganToSee;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Rejuvenate;
using Content.Shared.Traits;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     What a body loses with its parts, and gets back with them.
/// </summary>
[TestFixture]
[TestOf(typeof(OrganRegenerationSystem)), TestOf(typeof(RequiresOrganToSeeSystem))]
[TestOf(typeof(RemoveRandomOrganSystem)), TestOf(typeof(KsSurgicalWoundsSystem))]
public sealed class KsOrganLossTest : GameTest
{
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly ProtoId<TraitPrototype> Amputee = "Amputee";
    private static readonly ProtoId<OrganCategoryPrototype> Eyes = "Eyes";
    private static readonly ProtoId<OrganCategoryPrototype> Leg = "LegLeft";
    private static readonly ProtoId<OrganCategoryPrototype> Arm = "ArmLeft";

    [Test]
    public async Task RejuvenatingGrowsPartsAndSightBack()
    {
        var body = await SpawnHuman();
        await Server.WaitAssertion(() =>
        {
            var categories = Categories(body);
            var blindableComponent = SEntMan.GetComponent<BlindableComponent>(body);
            Assert.That(blindableComponent.IsBlind, Is.False, "precondition: sees");

            SEntMan.System<DismembermentSystem>().DismemberPart(body, Organ(body, Leg));
            Assert.That(blindableComponent.IsBlind, Is.False, "losing a leg blinded them");

            SEntMan.System<DismembermentSystem>().DismemberPart(body, Organ(body, Eyes));
            Assert.That(blindableComponent.IsBlind, "a body without eyes should be blind");

            SEntMan.EventBus.RaiseLocalEvent(body, new RejuvenateEvent());
            Assert.That(Categories(body), Is.EquivalentTo(categories), "rejuvenating should grow back every part, and what was on it");
            Assert.That(blindableComponent.IsBlind, Is.False, "eyes that grew back should see");
        });
    }

    [Test]
    public async Task AnAmputeeSpawnsMissingOneOfTheTraitsParts()
    {
        var body = await SpawnHuman();
        var losable = new List<ProtoId<OrganCategoryPrototype>>();
        await Server.WaitAssertion(() =>
        {
            foreach (var special in SProtoMan.Index(Amputee).Specials)
                special.AfterEquip(body);
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            var special = SProtoMan.Index(Amputee).Specials.OfType<Content.Server.Jobs.AddComponentSpecial>().Single();
            var removeComponent = special.Components.Values.Select(entry => entry.Component).OfType<RemoveRandomOrganComponent>().Single();
            losable.AddRange(removeComponent.Categories);

            Assert.That(losable.Except(Categories(body)).Count(), Is.EqualTo(1), "exactly one of the parts the trait can take should be missing");
        });
    }

    /// <summary>
    ///     Amputating leaves a wound, which goes when the arm is put back.
    /// </summary>
    [Test]
    public async Task PuttingAnAmputatedArmBackHealsTheWound()
    {
        var body = await SpawnHuman();
        var surgeon = await SpawnHuman();
        var arm = EntityUid.Invalid;
        BaseContainer armContainer = default!;
        TakeOrgan amputation = default!;
        await Server.WaitAssertion(() =>
        {
            amputation = SProtoMan.EnumeratePrototypes<ConstructionGraphPrototype>()
                .SelectMany(graph => graph.Nodes.Values)
                .SelectMany(node => node.Actions)
                .OfType<TakeOrgan>()
                .First(action => action.Category == Arm && action.Damage != null);

            arm = Organ(body, Arm);
            Assert.That(SEntMan.System<SharedContainerSystem>().TryGetContainingContainer(arm, out armContainer!));
            amputation.PerformAction(body, surgeon, SEntMan);
            Assert.That(WoundDamage(body, amputation.Damage!), Is.GreaterThan(0f), "amputating should hurt");
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.IsHolding(surgeon, arm), "the surgeon should end up holding the arm");
            Assert.That(handsSystem.TryDrop(surgeon, arm));

            var bloodstreamComponent = SEntMan.GetComponent<BloodstreamComponent>(body);
            var bleedBefore = bloodstreamComponent.BleedAmount;
            Assert.That(bleedBefore, Is.GreaterThan(0f), "amputating should bleed");

            Assert.That(SEntMan.System<SharedContainerSystem>().Insert(arm, armContainer), "precondition: the arm goes back on");
            Assert.That(WoundDamage(body, amputation.Damage!), Is.LessThan(0.01f), "the damage of the amputation should go once the arm is back");
            Assert.That(bloodstreamComponent.BleedAmount, Is.LessThanOrEqualTo(MathF.Max(0f, bleedBefore - amputation.Bleed)), "and its bleeding");
        });
    }

    private async Task<EntityUid> SpawnHuman()
    {
        var testMap = await Pair.CreateTestMap();
        var body = EntityUid.Invalid;
        await Server.WaitPost(() => body = SEntMan.SpawnEntity(Human, testMap.GridCoords));
        await Pair.RunTicksSync(3);
        return body;
    }

    private EntityUid Organ(EntityUid body, ProtoId<OrganCategoryPrototype> category)
    {
        Assert.That(SEntMan.System<BodyHierarchySystem>().TryGetOrgan(body, category, out var organ), $"precondition: has {category}");
        return organ!.Value.Owner;
    }

    private List<ProtoId<OrganCategoryPrototype>> Categories(EntityUid body)
    {
        return SEntMan.GetComponent<BodyComponent>(body).PresentOrganCategories.Keys.ToList();
    }

    /// <summary>
    ///     How much the body has of the types of damage in <paramref name="wound"/>.
    /// </summary>
    private float WoundDamage(EntityUid body, DamageSpecifier wound)
    {
        var damage = SEntMan.System<DamageableSystem>().GetAllDamage(body).DamageDict;
        return wound.DamageDict.Keys.Sum(type => (float)damage.GetValueOrDefault(type));
    }
}
