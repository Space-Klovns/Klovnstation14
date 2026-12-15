#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.HTN.Preconditions.Meters;
using Content.Server._KS14.NPC.Pinning;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The raid footsoldiers' data (private module): the pin's early replan fires at the meter level the HTN acts on, and each
///         gear made of a look and a weapon gets the look's clothes and the weapon's gun and pack whole.
/// </summary>
public sealed class KsRaidFootsoldierDataTest : GameTest
{
    private const string GearPrefix = "KsRaidFootsoldier";

    private readonly EntProtoId _pistol = "KsMobRaidFootsoldierPistol";
    private readonly ProtoId<HTNCompoundPrototype> _gunCombat = "KsRaidGunCombatCompound";

    /// <summary>
    ///     <see cref="NpcPinnableComponent.ReplanThreshold"/> asks for a replan when the meter reaches it; the gun compound's
    ///         meter checks decide what that replan does. Unequal, the replan comes too early to change anything, or the plan
    ///         changes only at the next regular replan.
    /// </summary>
    [Test]
    public async Task TestPinReplanThresholdEqualsTheHtnMeterMins()
    {
        var protoMan = Server.ProtoMan;
        if (!protoMan.HasIndex(_pistol))
            Assert.Ignore("the raid footsoldiers are in the private _KsModule submodule, which is not present");

        Assert.That(protoMan.Index(_pistol).TryComp<NpcPinnableComponent>(out var pinnableComponent, Server.ResolveDependency<IComponentFactory>()));
        var mins = new List<float>();
        CollectMeterMins(_gunCombat, pinnableComponent!.Meter, mins, new HashSet<string>());

        Assert.That(mins, Is.Not.Empty, "the gun compound should check the pin's meter");
        Assert.That(mins, Has.All.EqualTo(pinnableComponent.ReplanThreshold));
        await Task.CompletedTask;
    }

    /// <summary>
    ///     A gear with two parents, [ Look, Weapon ], has every slot of the look, the weapon's gun, and the weapon's pack
    ///         contents exactly: a storage list is replaced by a child's, not appended to.
    /// </summary>
    [Test]
    public async Task TestLookAndWeaponGearsMerge()
    {
        var protoMan = Server.ProtoMan;
        if (!protoMan.HasIndex(_pistol))
            Assert.Ignore("the raid footsoldiers are in the private _KsModule submodule, which is not present");

        var leaves = 0;
        foreach (var gear in protoMan.EnumeratePrototypes<StartingGearPrototype>().Where(g => g.ID.StartsWith(GearPrefix)))
        {
            if (gear.Parents is not { Length: 2 } parents)
                continue;

            leaves++;
            Assert.That(protoMan.TryGetMapping<StartingGearPrototype>(parents[0], out var lookMapping));
            Assert.That(protoMan.TryGetMapping<StartingGearPrototype>(parents[1], out var weaponMapping));

            foreach (var (slot, item) in Values(lookMapping!, "equipment"))
            {
                Assert.That(gear.Equipment.GetValueOrDefault(slot).Id, Is.EqualTo(item), $"{gear.ID}: the look's {slot}");
            }

            Assert.That(gear.Inhand.Select(i => i.Id), Is.EqualTo(List(weaponMapping!, "inhand")), $"{gear.ID}: the weapon's gun");
            Assert.That(weaponMapping!.TryGet<MappingDataNode>("storage", out var storage));
            Assert.That(gear.Storage["back"].Select(i => i.Id), Is.EqualTo(List(storage!, "back")),
                $"{gear.ID}: the weapon's pack, whole");
        }

        Assert.That(leaves, Is.GreaterThan(0), "no look-and-weapon gears found");
        await Task.CompletedTask;
    }

    private void CollectMeterMins(ProtoId<HTNCompoundPrototype> compound, string meter, List<float> mins, HashSet<string> visited)
    {
        if (!visited.Add(compound))
            return;

        foreach (var branch in Server.ProtoMan.Index(compound).Branches)
        {
            CollectMeterMins(branch.Preconditions, meter, mins);
            foreach (var task in branch.Tasks)
            {
                if (task is HTNPrimitiveTask primitive)
                    CollectMeterMins(primitive.Preconditions, meter, mins);
                else if (task is HTNCompoundTask compoundTask)
                    CollectMeterMins(compoundTask.Task, meter, mins, visited);
            }
        }
    }

    private static void CollectMeterMins(IEnumerable<HTNPrecondition> preconditions, string meter, List<float> mins)
    {
        foreach (var precondition in preconditions)
        {
            if (precondition is MeterPrecondition { Min: { } min } meterPrecondition && meterPrecondition.Meter == meter)
                mins.Add(min);
            else if (precondition is LogicOrPrecondition logicOr)
                CollectMeterMins(logicOr.Conditions, meter, mins);
        }
    }

    private static IEnumerable<(string Key, string Value)> Values(MappingDataNode mapping, string key)
    {
        if (!mapping.TryGet<MappingDataNode>(key, out var inner))
            yield break;

        foreach (var (entryKey, entryValue) in inner)
        {
            yield return (entryKey, ((ValueDataNode) entryValue).Value);
        }
    }

    private static List<string> List(MappingDataNode mapping, string key)
    {
        return mapping.TryGet<SequenceDataNode>(key, out var sequence)
            ? sequence.Select(node => ((ValueDataNode) node).Value).ToList()
            : new List<string>();
    }
}
