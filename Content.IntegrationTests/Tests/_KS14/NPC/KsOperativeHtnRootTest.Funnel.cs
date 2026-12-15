#nullable enable
using System.Linq;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Suppression;
using Content.Shared._KS14.NPC;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     The fatal funnel through the operative root: in a corridor one tile wide with a hostile at its mouth, an operative that
///         knows funnels (<c>NpcFunnel</c>) moves out of it, back if the hostile can shoot, on if it cannot; one without
///         does as it always did.
/// </summary>
public sealed partial class KsOperativeHtnRootTest
{
    private const string FunnelMob = "KsOperativeRootTestMobFunnel";
    private const string FunnelHostileMob = "KsOperativeRootTestMobFunnelHostile";

    [TestPrototypes]
    private const string FunnelPrototypes = @"
- type: entity
  parent: KsOperativeRootTestMobWithHands
  id: KsOperativeRootTestMobFunnel
  components:
  - type: NpcFunnel
    minTimeInFunnel: 0

# A hostile with hands, to hold the empty gun: the faction must be the operative's enemy, or perception drops it.
- type: entity
  parent: KsSquadTestMobNanoTrasen
  id: KsOperativeRootTestMobFunnelHostile
  components:
  - type: Hands
  - type: CombatMode
";

    private static void StageFunnelHostile(IEntityManager entManager, EntityUid mobUid, EntityUid gridUid, bool kept, bool empty = false)
    {
        var hostileUid = SpawnAt(entManager, empty ? FunnelHostileMob : NanoTrasenMob, gridUid, 1, 3); // one with hands, to hold the gun

        // Reloading: a gun in its hands with nothing in it.
        if (empty)
        {
            StageArmed(entManager, hostileUid);
            StageEmptyGun(entManager, hostileUid);
        }

        entManager.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(hostileUid);
        var now = Robust.Shared.IoC.IoCManager.Resolve<IGameTiming>().CurTime;
        entManager.System<NpcPerceptionSystem>().SetContact(mobUid, hostileUid, new NpcContact(NpcContactState.Visible,
            now, now, now, entManager.GetComponent<TransformComponent>(hostileUid).Coordinates, default, null, Reacted: true));


        // Kept down by a squadmate's suppressive fire.
        if (kept)
        {
            var suppressorUid = SpawnAt(entManager, HandsMob, gridUid, 5, 0);
            entManager.System<NpcSuppressiveFireSystem>().Start(suppressorUid,
                entManager.GetComponent<TransformComponent>(hostileUid).Coordinates, System.TimeSpan.FromSeconds(60), hostileUid);
        }
    }

    private async Task<Content.Server.NPC.HTN.HTNPlan> PlanInFunnel(string mobPrototype, bool kept, bool empty = false)
    {
        return await PlanOperative(pendingSensorData: false, recentlyFought: true, mobPrototype: mobPrototype, withCorridor: true,
            stage: (entManager, mobUid, gridUid) =>
            {
                StageArmed(entManager, mobUid);
                StageFunnelHostile(entManager, mobUid, gridUid, kept, empty);
            });
    }

    /// <summary>
    ///     A funnel-aware operative in a one-wide corridor with a hostile at its mouth takes the funnel branch, a plain one does
    ///         not.
    /// </summary>
    [Test]
    public async Task TestFunnelAwareOperativeLeavesTheFunnel()
    {
        var aware = await PlanInFunnel(FunnelMob, kept: false);
        var plain = await PlanInFunnel(HandsMob, kept: false);

        Assert.Multiple(() =>
        {
            Assert.That(aware.Tasks.Any(task => task.Operator is TacticalPositionOperator { Key: "FunnelPosition", FovReferenceCoordinatesKey: null }),
                $"aware: back to the last corner, got: {Describe(aware)} / {string.Join(',', aware.Tasks.Select(t => (t.Operator as TacticalPositionOperator)?.Key))}");
            Assert.That(plain.Tasks.Any(task => task.Operator is TacticalPositionOperator { Key: "FunnelPosition" }), Is.False,
                $"plain: no funnel branch, got: {Describe(plain)}");
        });
    }

    /// <summary>
    ///     With the hostile kept down by suppressive fire, it goes on instead: the forward spot.
    /// </summary>
    [Test]
    public async Task TestFunnelAwareOperativePushesThroughAHostileKeptDown()
    {
        var plan = await PlanInFunnel(FunnelMob, kept: true);

        Assert.That(plan.Tasks.Any(task => task.Operator is TacticalPositionOperator { Key: "FunnelPosition", FovReferenceCoordinatesKey: not null }),
            $"expected the forward spot, got: {Describe(plan)}");
    }

    /// <summary>
    ///     A hostile holding an empty gun is reloading, and is gone through, as one kept down is.
    /// </summary>
    [Test]
    public async Task TestFunnelAwareOperativePushesThroughAReloadingHostile()
    {
        var plan = await PlanInFunnel(FunnelMob, kept: false, empty: true);

        Assert.That(plan.Tasks.Any(task => task.Operator is TacticalPositionOperator { Key: "FunnelPosition", FovReferenceCoordinatesKey: not null }),
            $"expected the forward spot, got: {Describe(plan)}");
    }
}
