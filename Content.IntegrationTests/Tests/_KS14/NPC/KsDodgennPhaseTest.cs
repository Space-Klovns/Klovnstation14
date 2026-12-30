#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Combat;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators.Interactions;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared._KS14.GunDodger;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The operators behind the Dodgenn's phases: drawing and throwing away its pistol, and dropping its dodge chance
///         when phase one ends. Also that the boss dies rather than being gibbed.
/// </summary>
public sealed class KsDodgennPhaseTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId DodgennBoss = "KsMobDodgennBoss";
    private static readonly EntProtoId DodgennBossPhaseTwo = "KsMobDodgennBossPhaseTwo";
    private readonly EntProtoId _phaseMob = "KsDodgennPhaseTestMob";
    private readonly EntProtoId _item = "KsDodgennPhaseTestItem";
    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";
    private static readonly ProtoId<DamageTypePrototype> HeatDamage = "Heat";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsDodgennPhaseTestMob
  components:
  - type: Hands
  - type: GunDodger
    dodgeChance: 0.9

- type: entity
  id: KsDodgennPhaseTestItem
  components:
  - type: Item
";

    /// <summary>
    ///     The operators, on a mob of the test's own: one puts an item into its hand, one deletes it again, and one changes
    ///         how likely it is to dodge.
    /// </summary>
    [Test]
    public async Task TestPhaseOperators()
    {
        var pair = Pair;
        var server = pair.Server;
        var entManager = server.EntMan;
        var testMap = await pair.CreateTestMap();

        EntityUid itemUid = default;

        await server.WaitAssertion(() =>
        {
            var handsSystem = entManager.System<SharedHandsSystem>();
            var mobUid = entManager.SpawnEntity(_phaseMob, testMap.GridCoords);
            // Two hands, as the boss has: the item belongs in the active one.
            handsSystem.AddHand(mobUid, "left", HandLocation.Left);
            handsSystem.AddHand(mobUid, "right", HandLocation.Right);
            Assert.That(handsSystem.TrySetActiveHand(mobUid, "right"), "precondition: the right hand is active");
            var blackboard = new NPCBlackboard();
            blackboard.SetValue(NPCBlackboard.Owner, mobUid);

            Assert.That(RunOperator(entManager, new SpawnInHandOperator { Proto = _item }, blackboard), Is.EqualTo(HTNOperatorStatus.Finished),
                "the item should have been put in its hand");
            Assert.That(handsSystem.TryGetActiveItem(mobUid, out var heldUid), "the item should be in the active hand");
            itemUid = heldUid!.Value;
            Assert.That(entManager.GetComponent<MetaDataComponent>(itemUid).EntityPrototype?.ID, Is.EqualTo(_item.Id), "it should be the item asked for");

            Assert.That(RunOperator(entManager, new DeleteActiveHandItemOperator(), blackboard), Is.EqualTo(HTNOperatorStatus.Finished),
                "deleting the held item should finish");

            const float dodgeChance = 0.3f;
            var dodgerComponent = entManager.GetComponent<GunDodgerComponent>(mobUid);
            Assert.That(dodgerComponent.DodgeChance, Is.GreaterThan(dodgeChance + 0.1f), "the mob should start out dodging more, or the test proves nothing");
            Assert.That(RunOperator(entManager, new SetDodgeChanceOperator { DodgeChance = dodgeChance }, blackboard), Is.EqualTo(HTNOperatorStatus.Finished),
                "setting the dodge chance should finish");
            Assert.That(dodgerComponent.DodgeChance, Is.EqualTo(dodgeChance).Within(0.0001f), "it should dodge as much as it was told to");
        });

        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            Assert.That(entManager.Deleted(itemUid), "the item should be deleted, not dropped");
        });
    }

    private static HTNOperatorStatus RunOperator<T>(IEntityManager entManager, T htnOperator, NPCBlackboard blackboard) where T : HTNOperator
    {
        entManager.EntitySysManager.DependencyCollection.InjectDependencies(htnOperator, oneOff: true);
        return htnOperator.Update(blackboard, 0f);
    }

    /// <summary>
    ///     The phase two variant spawns with the phase two marker on its blackboard (NpcInitialVirtualMarkers), and the
    ///         ordinary boss without it, dodging more: phase one is built round shots that hardly ever hit.
    /// </summary>
    [Test]
    public async Task TestPhaseTwoVariantStartsInPhaseTwo()
    {
        var pair = Pair;
        var server = pair.Server;
        var entManager = server.EntMan;
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var phaseTwoUid = entManager.SpawnEntity(DodgennBossPhaseTwo, testMap.GridCoords);
            var phaseOneUid = entManager.SpawnEntity(DodgennBoss, testMap.GridCoords);

            Assert.Multiple(() =>
            {
                Assert.That(HasVirtualMarkerPrecondition.HasMarker(entManager.GetComponent<HTNComponent>(phaseTwoUid).Blackboard, "DodgennPhaseTwo", entManager),
                    "the phase two variant should start with the marker");
                Assert.That(HasVirtualMarkerPrecondition.HasMarker(entManager.GetComponent<HTNComponent>(phaseOneUid).Blackboard, "DodgennPhaseTwo", entManager), Is.False,
                    "the ordinary boss should not");
                Assert.That(entManager.System<SharedHandsSystem>().CountFreeHands(phaseOneUid), Is.GreaterThan(0),
                    "the ordinary boss needs a free hand to draw its pistol into");
                Assert.That(entManager.GetComponent<GunDodgerComponent>(phaseOneUid).DodgeChance, Is.GreaterThan(entManager.GetComponent<GunDodgerComponent>(phaseTwoUid).DodgeChance),
                    "the ordinary boss should dodge more than it does in phase two");
            });
        });
    }

    /// <summary>
    ///     Far more damage than kills it, of the types an ordinary mob is gibbed or burnt to ash by, leaves the boss a
    ///         dead body to loot rather than deleting it.
    /// </summary>
    [TestCase("Blunt")]
    [TestCase("Heat")]
    public async Task TestBossDiesWithoutBeingDestroyed(string damageTypeName)
    {
        var server = Pair.Server;
        var entManager = server.EntMan;
        var testMap = await Pair.CreateTestMap();
        var damageType = damageTypeName == "Blunt" ? BluntDamage : HeatDamage;

        EntityUid bossUid = default;

        await server.WaitPost(() =>
        {
            bossUid = entManager.SpawnEntity(DodgennBoss, testMap.GridCoords);
            entManager.GetComponent<HTNComponent>(bossUid).Enabled = false;

            var damage = new DamageSpecifier(SProtoMan.Index(damageType), 10000);
            entManager.System<DamageableSystem>().TryChangeDamage(bossUid, damage, ignoreResistances: true);
        });

        await server.WaitRunTicks(1);

        await server.WaitAssertion(() =>
        {
            Assert.That(entManager.Deleted(bossUid), Is.False, $"{damageTypeName} damage should not destroy the boss");
            Assert.That(entManager.System<MobStateSystem>().IsDead(bossUid), $"{damageTypeName} damage should kill the boss");
        });
    }
}
