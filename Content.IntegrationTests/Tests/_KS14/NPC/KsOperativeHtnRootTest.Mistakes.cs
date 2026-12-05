#nullable enable
using System.Linq;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators.Interactions;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     Reloading in the open (<see cref="KsNpcOpenReloadSystem"/>) through the operatives' real reload under fire: rolled to,
///         it swaps the magazine where it stands; rolled not to, or without the settings (the Field Commander's operatives), it
///         retreats to cover first, as before.
/// </summary>
public sealed partial class KsOperativeHtnRootTest
{
    private readonly EntProtoId _openReloadSettings = "KsOperativeRootTestOpenReload";
    private readonly EntProtoId _neverOpenReloadSettings = "KsOperativeRootTestNeverOpenReload";

    // The module's.
    private readonly ProtoId<HTNCompoundPrototype> _reloadCompound = "KsOperativeReloadActiveGunCompound";

    [TestPrototypes]
    private const string MistakesPrototypes = @"
- type: entity
  id: KsOperativeRootTestOpenReload
  categories: [ HideSpawnMenu ]
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    mistakes:
      openReloadChance: 1

- type: entity
  id: KsOperativeRootTestNeverOpenReload
  categories: [ HideSpawnMenu ]
  components:
  - type: KsNpcFairness
    draw:
      time: 0
    mistakes:
      openReloadChance: 0
";

    public enum OpenReloadPlanCase
    {
        /// <summary>Rolled to reload in the open as its gun ran dry: swaps where it stands.</summary>
        RolledOpen,
        /// <summary>Rolled not to: retreats first.</summary>
        RolledCover,
        /// <summary>Without the settings, as the Field Commander's: retreats first.</summary>
        NoSettings,
    }

    /// <summary>
    ///     Its gun empty and a magazine on it, the reload under fire swaps the magazine either way, and goes to cover first
    ///         unless it rolled to reload in the open.
    /// </summary>
    [TestCase(OpenReloadPlanCase.RolledOpen)]
    [TestCase(OpenReloadPlanCase.RolledCover)]
    [TestCase(OpenReloadPlanCase.NoSettings)]
    public async Task TestReloadInTheOpenWhenRolled(OpenReloadPlanCase planCase)
    {
        var plan = await PlanOperative(pendingSensorData: false, recentlyFought: true, knownThreat: true, mobPrototype: CarryingMob,
            root: _reloadCompound,
            stage: (entManager, mobUid, _) =>
            {
                StageArmed(entManager, mobUid);
                entManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().AddHand(mobUid, "left", Content.Shared.Hands.Components.HandLocation.Left);
                StageEmptyGun(entManager, mobUid);
                StageCarried(entManager, mobUid, "MagazinePistol");

                if (planCase == OpenReloadPlanCase.NoSettings)
                    return;

                var settings = planCase == OpenReloadPlanCase.RolledOpen ? _openReloadSettings : _neverOpenReloadSettings;
                entManager.AddComponents(mobUid, Pair.Server.ProtoMan.Index(settings));
                entManager.System<KsNpcOpenReloadSystem>().NoteRanDry((mobUid, entManager.GetComponent<KsNpcFairnessComponent>(mobUid)));
            });

        Assert.Multiple(() =>
        {
            Assert.That(plan.Tasks.Any(task => task.Operator is SwapToFreeHandOperator), $"it should reload, got: {Describe(plan)}");
            Assert.That(plan.Tasks.Any(task => task.Operator is TacticalPositionOperator { Key: "RetreatTarget" }),
                Is.EqualTo(planCase != OpenReloadPlanCase.RolledOpen),
                $"retreat before the reload: got {Describe(plan)}");
        });
    }
}
