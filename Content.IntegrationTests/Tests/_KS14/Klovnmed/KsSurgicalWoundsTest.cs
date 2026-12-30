#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Construction.Completions;
using Content.Server._KS14.Klovnmed.SurgicalWounds;
using Content.Shared._KS14.Klovnmed;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     The wound an amputation leaves.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSurgicalWoundsSystem))]
public sealed class KsSurgicalWoundsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly ProtoId<OrganCategoryPrototype> Arm = "ArmLeft";

    /// <summary>
    ///     Amputating leaves a wound, which goes when the arm is put back.
    /// </summary>
    [Test]
    public async Task PuttingAnAmputatedArmBackHealsTheWound()
    {
        var testMap = await Pair.CreateTestMap();
        var body = EntityUid.Invalid;
        var surgeon = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            body = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            surgeon = SEntMan.SpawnEntity(Human, testMap.GridCoords);
        });
        await Pair.RunTicksSync(3);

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

    private EntityUid Organ(EntityUid body, ProtoId<OrganCategoryPrototype> category)
    {
        Assert.That(SEntMan.System<BodyHierarchySystem>().TryGetOrgan(body, category, out var organ), $"precondition: has {category}");
        return organ!.Value.Owner;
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
