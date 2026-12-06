#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server._KS14.NPC.Voices;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC.Fairness;

/// <summary>
///     The draw (<see cref="KsNpcDrawSystem"/>): an NPC with <see cref="KsNpcFairnessComponent"/> holds its first shot at a
///         target it has just seen for its draw time, times the factors that apply, shouts its Contact callout once, and
///         switches targets mid-fight quicker. One without the component fires as it always has.
/// </summary>
public sealed class KsNpcDrawTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly string _plainShooter = "KsDrawTestPlainShooter";
    private readonly string _drawShooter = "KsDrawTestShooter";
    private readonly string _darkShooter = "KsDrawTestDarkShooter";
    private readonly string _gun = "WeaponLaserCarbine";

    /// <summary>
    ///     How soon a shooter without the draw fires: the gun comes up only so fast after it is picked up.
    /// </summary>
    private const float ControlFireTime = 1f;

    // Perception's darkAimLightLevel 0 means nothing is too dark to aim at, so only the dark shooter, at 2 (everything
    //   is), gets the dark factor, whatever the test map's light.
    [TestPrototypes]
    private const string Prototypes = @"
- type: localizedDataset
  id: KsDrawTestContactLines
  values:
    prefix: ks-raid-scavenger-line-contact-
    count: 1

- type: npcVoiceSet
  id: KsDrawTestVoice
  callouts:
    Contact: KsDrawTestContactLines

- type: entity
  parent: KsSquadTestMobSyndicate
  id: KsDrawTestPlainShooter
  components:
  - type: Hands
  - type: CombatMode
  - type: NpcPerception
    darkAimLightLevel: 0
  - type: NpcVoiceSet
    set: KsDrawTestVoice

- type: entity
  parent: KsDrawTestPlainShooter
  id: KsDrawTestShooter
  components:
  - type: KsNpcFairness
    draw:
      time: 2
      surpriseFactor: 2
      behindFactor: 1.5
      darkFactor: 1.5
      maxFactor: 2.6
      forgetTime: 1
      retargetFactor: 0.2
      alertMarker: KsDrawTestAlert
      sharedLineCooldownKey: KsDrawTestLineCooldown
      shoutCooldown: 5

- type: entity
  parent: KsDrawTestShooter
  id: KsDrawTestDarkShooter
  components:
  - type: NpcPerception
    darkAimLightLevel: 2
";

    public enum DrawCase
    {
        /// <summary>Without the component: fires at once.</summary>
        Control,
        /// <summary>Not in a fight, facing the target.</summary>
        Surprised,
        /// <summary>The alert marker set, facing the target.</summary>
        Alert,
        /// <summary>Not in a fight, facing away.</summary>
        SurprisedFromBehind,
        /// <summary>The alert marker set, facing the target, in the dark.</summary>
        AlertInTheDark,
    }

    /// <summary>
    ///     No shot before 0.8 of the expected draw, and one within half a second of it; the control fires within
    ///         <see cref="ControlFireTime"/>, before any draw here could have let it.
    /// </summary>
    [TestCase(DrawCase.Control)]
    [TestCase(DrawCase.Surprised)]
    [TestCase(DrawCase.Alert)]
    [TestCase(DrawCase.SurprisedFromBehind)]
    [TestCase(DrawCase.AlertInTheDark)]
    public async Task TestDrawDelaysFirstShot(DrawCase drawCase)
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var prototype = drawCase switch
        {
            DrawCase.Control => _plainShooter,
            DrawCase.AlertInTheDark => _darkShooter,
            _ => _drawShooter,
        };

        EntityUid shooterUid = default;
        EntityUid targetUid = default;
        EntityUid gunUid = default;
        var expectedDraw = 0f;

        await Pair.Server.WaitPost(() =>
        {
            (shooterUid, targetUid, gunUid) = SpawnArmedShooter(entManager, gridUid, prototype, 5, 0);
            var alert = drawCase is DrawCase.Alert or DrawCase.AlertInTheDark;
            Face(entManager, shooterUid, targetUid, away: drawCase == DrawCase.SurprisedFromBehind);

            if (entManager.TryGetComponent<KsNpcFairnessComponent>(shooterUid, out var fairnessComponent))
            {
                var settings = fairnessComponent.Draw;
                var factor = 1f;
                if (!alert)
                    factor *= settings.SurpriseFactor;
                if (drawCase == DrawCase.SurprisedFromBehind)
                    factor *= settings.BehindFactor;
                if (drawCase == DrawCase.AlertInTheDark)
                    factor *= settings.DarkFactor;

                expectedDraw = (float) settings.Time.TotalSeconds * MathF.Min(settings.MaxFactor, factor);

                if (alert)
                    SetMarker(entManager, shooterUid, settings.AlertMarker!);
            }

            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = targetUid;
        });

        var startAmmo = AmmoCount(entManager, gunUid);
        Assert.That(startAmmo, Is.GreaterThan(0));

        if (drawCase == DrawCase.Control)
        {
            await RunSeconds(ControlFireTime);
            Assert.That(AmmoCount(entManager, gunUid), Is.LessThan(startAmmo), "without the component it should fire at once");
            return;
        }

        Assert.That(expectedDraw * 0.8f, Is.GreaterThan(ControlFireTime), "precondition: a draw long enough to tell from no draw at all");

        await RunSeconds(expectedDraw * 0.8f);
        Assert.That(AmmoCount(entManager, gunUid), Is.EqualTo(startAmmo), $"it fired before its {expectedDraw}s draw");

        await RunSeconds(expectedDraw * 0.2f + 0.5f);
        Assert.That(AmmoCount(entManager, gunUid), Is.LessThan(startAmmo), $"it should fire once its {expectedDraw}s draw is done");
    }

    /// <summary>
    ///     A draw says the Contact callout once and holds the HTN's contact line back for as long; a draw straight after
    ///         that line was said says nothing. Without the component, the same voice says nothing.
    /// </summary>
    [Test]
    public async Task TestDrawShoutsOnce()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        var timing = Pair.Server.ResolveDependency<IGameTiming>();

        EntityUid shouterUid = default;
        EntityUid quietUid = default;
        EntityUid controlUid = default;
        EntityUid targetUid = default;
        string lineKey = default!;

        await Pair.Server.WaitPost(() =>
        {
            (shouterUid, targetUid, _) = SpawnArmedShooter(entManager, gridUid, _drawShooter, 5, 0);
            (quietUid, _, _) = SpawnArmedShooter(entManager, gridUid, _drawShooter, 5, 0, x: 0, y: 2, targetUid);
            (controlUid, _, _) = SpawnArmedShooter(entManager, gridUid, _plainShooter, 5, 0, x: 0, y: -2, targetUid);
            lineKey = entManager.GetComponent<KsNpcFairnessComponent>(quietUid).Draw.SharedLineCooldownKey!;

            // As if its HTN had just said its own contact line.
            entManager.GetComponent<HTNComponent>(quietUid).Blackboard.SetValue(lineKey, timing.CurTime + TimeSpan.FromSeconds(5));

            foreach (var uid in new[] { shouterUid, quietUid, controlUid })
            {
                Face(entManager, uid, targetUid, away: false);
                entManager.EnsureComponent<NPCRangedCombatComponent>(uid).Target = targetUid;
            }
        });

        await RunSeconds(0.3f);
        await Pair.Server.WaitPost(() =>
        {
            var now = timing.CurTime;
            var settings = entManager.GetComponent<KsNpcFairnessComponent>(shouterUid).Draw;

            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(shouterUid).DrawTarget, Is.EqualTo(targetUid));
            Assert.That(ContactHeldUntil(entManager, shouterUid), Is.GreaterThan(now), "the draw should say its Contact callout");
            Assert.That(ContactHeldUntil(entManager, shouterUid), Is.LessThanOrEqualTo(now + settings.ShoutCooldown));
            Assert.That(entManager.GetComponent<HTNComponent>(shouterUid).Blackboard.TryGetValue<TimeSpan>(lineKey, out var lineHeldUntil, entManager),
                "the draw should hold the HTN's contact line back");
            Assert.That(lineHeldUntil, Is.GreaterThan(now));

            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(quietUid).DrawTarget, Is.EqualTo(targetUid), "it still draws");
            Assert.That(ContactHeldUntil(entManager, quietUid), Is.EqualTo(TimeSpan.Zero), "it had just said its contact line");

            Assert.That(ContactHeldUntil(entManager, controlUid), Is.EqualTo(TimeSpan.Zero), "without the component it never shouts");
        });
    }

    /// <summary>
    ///     Firing at one target, a switch to another is drawn on for only <see cref="KsNpcDrawSettings.RetargetFactor"/> of
    ///         the draw time: it fires before even an alert first sight would have let it.
    /// </summary>
    [Test]
    public async Task TestRetargetIsQuicker()
    {
        var (entManager, gridUid) = await SetUpOpenGrid();
        EntityUid shooterUid = default;
        EntityUid firstTargetUid = default;
        EntityUid secondTargetUid = default;
        EntityUid gunUid = default;
        KsNpcDrawSettings settings = default!;

        await Pair.Server.WaitPost(() =>
        {
            (shooterUid, firstTargetUid, gunUid) = SpawnArmedShooter(entManager, gridUid, _drawShooter, 5, 0);
            secondTargetUid = SpawnAt(entManager, NanoTrasenMob, gridUid, 4, 3);
            entManager.System<SharedGodmodeSystem>().EnableGodmode(secondTargetUid);
            settings = entManager.GetComponent<KsNpcFairnessComponent>(shooterUid).Draw;
            Face(entManager, shooterUid, firstTargetUid, away: false);
            entManager.EnsureComponent<NPCRangedCombatComponent>(shooterUid).Target = firstTargetUid;
        });

        var startAmmo = AmmoCount(entManager, gunUid);
        var fullDraw = (float) settings.Time.TotalSeconds * MathF.Min(settings.MaxFactor, settings.SurpriseFactor);
        await RunSeconds(fullDraw + 0.5f);
        Assert.That(AmmoCount(entManager, gunUid), Is.LessThan(startAmmo), "precondition: it should be firing at the first target");

        var retargetDraw = (float) settings.Time.TotalSeconds * settings.RetargetFactor;
        var deadline = retargetDraw + 1f; // room for the gun to come off its last shot at the first target
        Assert.That(deadline, Is.LessThan((float) settings.Time.TotalSeconds), "precondition: the switch must be told from a first sight");

        await Pair.Server.WaitPost(() =>
        {
            entManager.GetComponent<NPCRangedCombatComponent>(shooterUid).Target = secondTargetUid;
        });

        var ammoAtSwitch = AmmoCount(entManager, gunUid);
        await RunSeconds(retargetDraw * 0.8f);
        Assert.That(AmmoCount(entManager, gunUid), Is.EqualTo(ammoAtSwitch), $"it fired before its {retargetDraw}s switch");

        await RunSeconds(deadline - retargetDraw * 0.8f);
        await Pair.Server.WaitPost(() =>
        {
            Assert.That(entManager.GetComponent<KsNpcFairnessComponent>(shooterUid).DrawTarget, Is.EqualTo(secondTargetUid));
        });
        Assert.That(AmmoCount(entManager, gunUid), Is.LessThan(ammoAtSwitch), $"it should fire at the new target within {deadline}s");
    }

    private (EntityUid Shooter, EntityUid Target, EntityUid Gun) SpawnArmedShooter(IEntityManager entManager,
        EntityUid gridUid,
        string prototype,
        int targetX,
        int targetY,
        int x = 0,
        int y = 0,
        EntityUid? existingTargetUid = null)
    {
        var shooterUid = SpawnAt(entManager, prototype, gridUid, x, y);
        var targetUid = existingTargetUid ?? SpawnAt(entManager, NanoTrasenMob, gridUid, targetX, targetY);
        entManager.System<SharedGodmodeSystem>().EnableGodmode(targetUid);

        var handsSystem = entManager.System<SharedHandsSystem>();
        handsSystem.AddHand(shooterUid, "right", HandLocation.Right);
        var gunUid = entManager.SpawnEntity(_gun, entManager.GetComponent<TransformComponent>(shooterUid).Coordinates);
        Assert.That(handsSystem.TryPickup(shooterUid, gunUid, "right"));

        return (shooterUid, targetUid, gunUid);
    }

    private static void Face(IEntityManager entManager, EntityUid uid, EntityUid targetUid, bool away)
    {
        var transformSystem = entManager.System<SharedTransformSystem>();
        var bearing = (transformSystem.GetWorldPosition(targetUid) - transformSystem.GetWorldPosition(uid)).ToWorldAngle();
        transformSystem.SetWorldRotation(uid, away ? bearing + new Angle(Math.PI) : bearing);
    }

    private static void SetMarker(IEntityManager entManager, EntityUid uid, string marker)
    {
        entManager.GetComponent<HTNComponent>(uid).Blackboard.SetValue(EnsureVirtualMarkerOperator.MarkerSet, new HashSet<string> { marker });
    }

    private static TimeSpan ContactHeldUntil(IEntityManager entManager, EntityUid uid)
    {
        return entManager.GetComponent<NpcVoiceSetComponent>(uid).CalloutHeldUntil[(int) NpcCallout.Contact];
    }

    private static int AmmoCount(IEntityManager entManager, EntityUid gunUid)
    {
        var ev = new GetAmmoCountEvent();
        entManager.EventBus.RaiseLocalEvent(gunUid, ref ev);
        return ev.Count;
    }

    private async Task<(IEntityManager EntManager, EntityUid GridUid)> SetUpOpenGrid()
    {
        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var tileDefinitionManager = server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;

        await server.WaitPost(() =>
        {
            gridUid = MakeGrid(entManager, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-5, -5), new Vector2i(12, 5)).Owner;
        });

        return (entManager, gridUid);
    }
}
