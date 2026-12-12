#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The new-life rule is a cvar: on, a player's next body can't take what an earlier one wore; off, nothing is
///         stamped and nothing is refused. Uses <see cref="KsRaidOwnershipTest"/>'s prototypes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidOwnershipSystem))]
public sealed class KsRaidNewLifeRuleCVarTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string JumpsuitSlot = "jumpsuit";

    private readonly EntProtoId _itemPrototype = "KsTestOwnershipItem";
    private static readonly EntProtoId HumanPrototype = "MobHuman";

    [Test]
    public async Task OnlyRefusesWhileTheCVarIsOn([Values] bool ruleOn)
    {
        await OverrideCVar(Side.Server, KsCCVars.ExtractionNewLifeRule, ruleOn);
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var firstBody = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            var secondBody = SSpawnAtPosition(HumanPrototype, map.GridCoords);
            SEntMan.System<SharedGodmodeSystem>().EnableGodmode(secondBody);

            var ownership = SEntMan.System<KsRaidOwnershipSystem>();
            var user = new NetUserId(Guid.NewGuid());
            ownership.SetOwner(firstBody, user);
            ownership.SetOwner(secondBody, user);

            var inventory = SEntMan.System<InventorySystem>();
            var item = SSpawnAtPosition(_itemPrototype, map.GridCoords);
            Assert.That(inventory.TryEquip(firstBody, item, JumpsuitSlot, silent: true, force: true));
            SEntMan.System<MobStateSystem>().ChangeMobState(firstBody, MobState.Dead);

            Assert.That(SEntMan.HasComponent<KsRaidLastHolderComponent>(item), Is.EqualTo(ruleOn), "the item is stamped only under the rule");
            Assert.That(inventory.CanUnequip(secondBody, firstBody, JumpsuitSlot, out _), Is.Not.EqualTo(ruleOn),
                "the same player's next body is refused only under the rule");
        });
    }
}
