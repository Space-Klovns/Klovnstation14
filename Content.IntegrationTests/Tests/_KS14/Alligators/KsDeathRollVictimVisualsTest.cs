using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Alligators;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Alligators;
using Content.Server.Gravity;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Alligators;
using Content.Shared.Buckle.Components;
using Content.Shared.CombatMode;
using Content.Shared.Gravity;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Alligators;

/// <summary>
///     A death roll's victim is drawn along the alligator and rolled over, whatever way they face themselves.
/// </summary>
[TestFixture]
[TestOf(typeof(KsDeathRollVictimVisualsSystem))]
public sealed class KsDeathRollVictimVisualsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId AlligatorPrototype = "KsMobSpaceAlligator";
    private static readonly EntProtoId HumanPrototype = "MobHuman";

    // Drawn lower than a lying victim would be under the real alligator's depth, so the roll's own limit is what shows.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsDeathRollVisualsTestLowAlligator
  parent: KsMobSpaceAlligator
  components:
  - type: Sprite
    drawdepth: Items
";

    private readonly EntProtoId _lowAlligatorPrototype = "KsDeathRollVisualsTestLowAlligator";

    /// <summary>
    ///     Has an alligator take hold of a knocked-down human, who turns away from it.
    /// </summary>
    private async Task<(EntityUid Alligator, EntityUid Victim, TimeSpan RollDuration)> GrabAsync(
        TestMapData map,
        EntProtoId alligatorPrototype,
        Vector2? alligatorPosition = null,
        Vector2? victimPosition = null)
    {
        EntityUid alligatorUid = default;
        EntityUid victimUid = default;
        var rollDuration = TimeSpan.Zero;

        await Server.WaitAssertion(() =>
        {
            var gravity = SEntMan.EnsureComponent<GravityComponent>(map.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(map.Grid.Owner, gravity);
            alligatorUid = SSpawnAtPosition(alligatorPrototype, map.GridCoords.Offset(alligatorPosition ?? new Vector2(0.2f, 0.2f)));
            // Off to one side, so the alligator has to turn to take hold.
            victimUid = SSpawnAtPosition(HumanPrototype, map.GridCoords.Offset(victimPosition ?? new Vector2(0.8f, 0.5f)));

            SEntMan.RemoveComponent<HTNComponent>(alligatorUid);
            SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(alligatorUid, true);
            rollDuration = SComp<KsAlligatorComponent>(alligatorUid).RollDuration;

            Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(victimUid, rollDuration), Is.True);
            Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(
                alligatorUid, alligatorUid, SComp<MeleeWeaponComponent>(alligatorUid), victimUid), Is.True);
            Assert.That(SComp<BuckleComponent>(victimUid).BuckledTo, Is.EqualTo(alligatorUid));

            // The victim turning, as combat mode makes them, must not show.
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(victimUid, Angle.FromDegrees(135));
        });

        return (alligatorUid, victimUid, rollDuration);
    }

    [Test]
    public async Task VictimLiesAlongAlligatorAndRollsUntilReleased()
    {
        var map = await Pair.CreateTestMap();
        var (alligatorUid, victimUid, rollDuration) = await GrabAsync(map, AlligatorPrototype);

        await Pair.RunTicksSync(10);

        var clientVictimUid = ToClientUid(victimUid);
        var clientAlligatorUid = ToClientUid(alligatorUid);
        var facings = new HashSet<Direction>();
        var samples = (int)(rollDuration.TotalSeconds * Server.Timing.TickRate / 2);
        for (var sample = 0; sample < samples; sample += 5)
        {
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() =>
            {
                var sprite = CComp<SpriteComponent>(clientVictimUid);
                Assert.That(sprite.EnableDirectionOverride, Is.True);
                facings.Add(sprite.DirectionOverride);

                // Head away from the alligator: an upright sprite's head is to the north, the opposite of angle zero.
                var alligatorFacing = CEntMan.System<SharedTransformSystem>().GetWorldRotation(clientAlligatorUid) +
                    Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation;
                var headDirection = sprite.Rotation + Math.PI;
                Assert.That(Math.Abs(Angle.ShortestDistance(headDirection, alligatorFacing).Theta), Is.LessThan(0.01));
            });
        }

        Assert.That(facings, Has.Count.GreaterThan(2), "The victim was not rolled through its facings.");

        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(alligatorUid, MobState.Dead));
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
            Assert.That(CComp<SpriteComponent>(clientVictimUid).EnableDirectionOverride, Is.False));
    }

    /// <summary>
    ///     The victim is drawn under the alligator for as long as it rolls them, whichever way the alligator faces, and
    ///     drawn at the depth they would have had without the roll once it ends, whichever way it faced when it began.
    /// </summary>
    /// <remarks>
    ///     A strap facing north draws whoever is buckled to it under it as well. If the roll remembered the depth it
    ///     found, it would find that one when the alligator faces north as it takes hold, and put it back after the
    ///     alligator turned away, leaving the victim under chairs and tables.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public async Task VictimIsDrawnUnderAlligatorAndGetsItsOwnDepthBack(bool facingNorthAtTheGrab)
    {
        var map = await Pair.CreateTestMap();
        // The alligator turns to take hold, so it faces the victim as it does: put them on the line it should face.
        var (alligatorUid, victimUid, _) = await GrabAsync(
            map,
            _lowAlligatorPrototype,
            alligatorPosition: new Vector2(0.2f, facingNorthAtTheGrab ? 0.2f : 0.8f),
            victimPosition: new Vector2(0.2f, facingNorthAtTheGrab ? 0.8f : 0.2f));
        await Pair.RunTicksSync(10);
        var clientVictimUid = ToClientUid(victimUid);
        var clientAlligatorUid = ToClientUid(alligatorUid);

        // Someone knocked down the same way and never grabbed: the depth the victim has without the roll.
        EntityUid controlUid = default;
        await Server.WaitPost(() =>
        {
            controlUid = SSpawnAtPosition(HumanPrototype, map.GridCoords.Offset(new Vector2(0.9f, 0.1f)));
            Assert.That(SEntMan.System<SharedStunSystem>().TryKnockdown(controlUid, TimeSpan.FromMinutes(5)), Is.True);
        });
        await Pair.RunTicksSync(10);
        var clientControlUid = ToClientUid(controlUid);

        var eyeRotation = Angle.Zero;
        await Client.WaitPost(() => eyeRotation = Client.ResolveDependency<IEyeManager>().CurrentEye.Rotation);

        // The angle that makes the alligator face the screen's north, or away from it.
        var north = Angle.FromDegrees(180) - eyeRotation;
        var notNorth = Angle.Zero - eyeRotation;
        await Client.WaitPost(() => Assert.That(
            (CEntMan.System<SharedTransformSystem>().GetWorldRotation(clientAlligatorUid) + eyeRotation).GetCardinalDir() == Direction.North,
            Is.EqualTo(facingNorthAtTheGrab),
            "the alligator faces the way the test sets it up to as it takes hold"));

        await Client.WaitPost(() =>
        {
            var alligatorDepth = CComp<SpriteComponent>(clientAlligatorUid).DrawDepth;
            var victimDepth = CComp<SpriteComponent>(clientVictimUid).DrawDepth;
            var controlDepth = CComp<SpriteComponent>(clientControlUid).DrawDepth;
            Assert.That(victimDepth, Is.EqualTo(alligatorDepth - 1), "under the alligator as the roll begins");
            Assert.That(controlDepth, Is.GreaterThan(victimDepth),
                "the control is not under it: the depths below mean something");
        });

        // It turns mid-roll, through every way it can face.
        foreach (var facing in new[] { notNorth, north, notNorth })
        {
            await FaceAlligatorAsync(alligatorUid, facing);
            await Client.WaitPost(() => Assert.That(
                CComp<SpriteComponent>(clientVictimUid).DrawDepth,
                Is.EqualTo(CComp<SpriteComponent>(clientAlligatorUid).DrawDepth - 1),
                "under the alligator after it turned"));
        }

        await Server.WaitPost(() => SEntMan.System<MobStateSystem>().ChangeMobState(alligatorUid, MobState.Dead));
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.HasComponent<KsDeathRollVictimComponent>(clientVictimUid), Is.False, "the roll ended");
            Assert.That(CComp<SpriteComponent>(clientVictimUid).DrawDepth,
                Is.EqualTo(CComp<SpriteComponent>(clientControlUid).DrawDepth),
                "the victim has the depth they would have without the roll");
        });
    }

    /// <summary>
    ///     The alligator's depth moving mid-roll without the draw-depth coordinator (lying down) takes the
    ///         victim along, still under it.
    /// </summary>
    [Test]
    public async Task VictimFollowsTheAlligatorsDepthMidRoll()
    {
        var map = await Pair.CreateTestMap();
        var (alligatorUid, victimUid, _) = await GrabAsync(map, AlligatorPrototype);
        await Pair.RunTicksSync(10);
        var clientVictimUid = ToClientUid(victimUid);
        var clientAlligatorUid = ToClientUid(alligatorUid);

        var depthBefore = 0;
        await Client.WaitPost(() =>
        {
            depthBefore = CComp<SpriteComponent>(clientAlligatorUid).DrawDepth;
            Assert.That(CComp<SpriteComponent>(clientVictimUid).DrawDepth, Is.LessThan(depthBefore),
                "precondition: under the alligator as the roll begins");
        });

        // Laid down as anything that floors a mob does it, without the stun's conditions in the way.
        await Server.WaitPost(() => Assert.That(
            SEntMan.System<StandingStateSystem>().Down(alligatorUid, playSound: false, dropHeldItems: false, force: true), Is.True));
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.HasComponent<KsDeathRollVictimComponent>(clientVictimUid), Is.True, "precondition: still rolling");
            var alligatorDepth = CComp<SpriteComponent>(clientAlligatorUid).DrawDepth;
            Assert.That(alligatorDepth, Is.LessThan(depthBefore), "precondition: lying down lowered the alligator");
            Assert.That(CComp<SpriteComponent>(clientVictimUid).DrawDepth, Is.LessThan(alligatorDepth),
                "the victim followed the alligator down, and is still under it");
        });
    }

    private async Task FaceAlligatorAsync(EntityUid alligatorUid, Angle rotation)
    {
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetLocalRotation(alligatorUid, rotation));
        await Pair.RunTicksSync(10);
    }
}
