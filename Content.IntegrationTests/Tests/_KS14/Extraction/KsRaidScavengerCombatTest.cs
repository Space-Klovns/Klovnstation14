#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Fairness;
using Content.Server._KS14.NPC.Meters;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Pinning;
using Content.Shared._KS14.NPC;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Physics;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: how a raid scavenger fights. Pinned by fire it can see the source of, it ducks out of that shooter's sight and
///         stays there; at a stand-off distance it backs off a hostile that is too near; it holds when it loses sight rather
///         than walking to where the hostile went; and with an empty gun it reloads from its backpack rather than charging.
///         The map, walls and hostile are the test's; every number read here (the pin threshold, the ranges) comes from the
///         scavenger's own prototype. The scavengers are the private module's, so without it the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidScavengerCombatTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // The module's.
    private readonly EntProtoId _scavenger = "KsMobRaidFootsoldierPistol";
    private readonly ProtoId<HTNCompoundPrototype> _scavengerRoot = "KsRaidFootsoldierCompound";
    private readonly ProtoId<NpcMeterPrototype> _suppressedMeter = "KsSuppressed";

    // Upstream's.
    private static readonly EntProtoId WallPrototype = "WallSolid";

    // A precise gun, which without the stand-off cap keeps a shooter at four and a half times its ideal range.
    private static readonly EntProtoId PreciseRifle = "WeaponRifleAk";

    private const string MaxFiringDistanceKey = "MaxFiringDistance";
    private const string MagazineSlotId = "gun_magazine";
    private const string ChamberSlotId = "gun_chamber";

    private void IgnoreWithoutModule()
    {
        if (!Server.ProtoMan.HasIndex(_scavengerRoot))
            Assert.Ignore("the raid scavengers are in the private _KsModule submodule, which is not present");
    }

    /// <summary>
    ///     A number from the scavenger's prototype blackboard.
    /// </summary>
    private float PrototypeBlackboardFloat(string key)
    {
        Assert.That(Server.ProtoMan.Index(_scavenger).TryComp(out HTNComponent? htnComponent, Server.EntMan.ComponentFactory),
            "the scavenger should think with HTN");
        Assert.That(htnComponent!.Blackboard.TryGetValue<float>(key, out var value, Server.EntMan),
            $"the scavenger's blackboard should set {key}");
        return value;
    }

    private float PrototypePinThreshold()
    {
        Assert.That(Server.ProtoMan.Index(_scavenger).TryComp(out NpcPinnableComponent? pinnableComponent, Server.EntMan.ComponentFactory),
            "the scavenger should be pinnable");
        return pinnableComponent!.ReplanThreshold;
    }

    private EntityUid SpawnHostile(EntityUid gridUid, float x, float y)
    {
        var hostileUid = Server.EntMan.SpawnAttachedTo(NanoTrasenMob, new EntityCoordinates(gridUid, new Vector2(x, y)));
        Server.EntMan.System<SharedGodmodeSystem>().EnableGodmode(hostileUid);
        return hostileUid;
    }

    private EntityUid SpawnScavenger(EntityUid gridUid, float x, float y)
    {
        var scavengerUid = Server.EntMan.SpawnAttachedTo(_scavenger, new EntityCoordinates(gridUid, new Vector2(x, y)));
        Server.EntMan.System<SharedGodmodeSystem>().EnableGodmode(scavengerUid);
        return scavengerUid;
    }

    private async Task<(EntityUid GridUid, MapId MapId)> MakeOpenGrid(Vector2i min, Vector2i max)
    {
        var map = await Pair.CreateTestMap();
        EntityUid gridUid = default;
        await Server.WaitPost(() =>
        {
            var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
            gridUid = MakeGrid(Server.EntMan, tileDefinitionManager, map.MapId, map.Grid, min, max).Owner;
            GiveGravity(Server.EntMan, gridUid);
        });
        return (gridUid, map.MapId);
    }

    private float DistanceBetween(EntityUid first, EntityUid second)
    {
        var transformSystem = Server.EntMan.System<SharedTransformSystem>();
        return (transformSystem.GetWorldPosition(first) - transformSystem.GetWorldPosition(second)).Length();
    }

    private bool InSight(EntityUid viewer, EntityUid target)
    {
        return Server.EntMan.System<SharedInteractionSystem>()
            .InRangeUnobstructed(viewer, target, range: 40f, collisionMask: CollisionGroup.Opaque);
    }

    /// <summary>
    ///     Samples in a row out of sight that count as waiting in cover rather than stepping about in a fight.
    /// </summary>
    private const int PinnedHiddenStreak = 15;

    /// <summary>
    ///     Set by a scavenger that ducks, to when it may again.
    /// </summary>
    private const string DuckDueAtKey = "PinnedCoverDueAt";

    [Test]
    public async Task TestPinnedScavengerDucksOutOfSightAndStaysOut()
    {
        IgnoreWithoutModule();

        var entManager = Server.EntMan;
        var meterSystem = entManager.System<NpcMeterSystem>();
        var transformSystem = entManager.System<SharedTransformSystem>();
        var pinThreshold = PrototypePinThreshold();
        var (gridUid, _) = await MakeOpenGrid(new Vector2i(-6, -40), new Vector2i(14, 8));

        // Two rows thirty tiles apart: a hostile in the corner of each, a long wall column with a doorway in line with it, and a
        //      scavenger before the wall in plain sight, with hidden tiles a few steps off to the side behind it. Row 0 is shot at; row 1 is the control, left alone.
        var hostiles = new EntityUid[2];
        var scavengers = new EntityUid[2];
        await Server.WaitPost(() =>
        {
            for (var row = 0; row < 2; row++)
            {
                var rowY = row == 0 ? 0 : -30; // far enough apart not to see each other
                for (var y = -8; y <= 8; y++)
                {
                    if (y != 0) // the doorway: shadow a few steps behind the wall, from wherever in the room the scavenger drifts to
                        entManager.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(6.5f, rowY + y + 0.5f)));
                }

                hostiles[row] = SpawnHostile(gridUid, 0.5f, rowY + 0.5f);
                scavengers[row] = SpawnScavenger(gridUid, 5.5f, rowY + 0.5f);

                // In company: one always on its own is defensive and takes cover with a shot, not out of sight (KsNpcSoloSystem).
                //      Behind the wall and asleep: awake, it may wander into the doorway and shoot, and the other then ducks to
                //      wait for its fire turn.
                var companionUid = SpawnScavenger(gridUid, 9.5f, rowY + 5.5f);
                entManager.System<NPCSystem>().SleepNPC(companionUid);
            }
        });

        await Pair.RunTicksSync(60);

        var peakMeter = 0f;
        var controlPeakMeter = 0f;
        var hiddenSamples = 0;
        var hiddenStreak = 0;
        var longestHiddenStreak = 0;
        var ducked = false;
        var controlDucked = false;

        // The hostile of row 0 fires at its scavenger, a round every few ticks, for about two seconds, then stops; sampled
        //      after that too, to see whether it stays out of sight.
        for (var tick = 0; tick < 300; tick += 4)
        {
            await Pair.RunTicksSync(4);
            await Server.WaitPost(() =>
            {
                if (tick < 100)
                {
                    var ev = new GunShotEvent(hostiles[0],
                        new List<(EntityUid?, IShootable)>(),
                        new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)),
                        transformSystem.GetMoverCoordinates(scavengers[0]));
                    entManager.EventBus.RaiseEvent(EventSource.Local, ref ev);
                }

                peakMeter = System.Math.Max(peakMeter, meterSystem.GetValue(scavengers[0], _suppressedMeter));
                controlPeakMeter = System.Math.Max(controlPeakMeter, meterSystem.GetValue(scavengers[1], _suppressedMeter));

                if (!InSight(scavengers[0], hostiles[0]))
                {
                    hiddenSamples++;
                    hiddenStreak++;
                    longestHiddenStreak = System.Math.Max(longestHiddenStreak, hiddenStreak);
                }
                else
                {
                    hiddenStreak = 0;
                }

                // The control fights as ever, and may back out through the doorway as it does, then hold there a while for having
                //      lost sight of the hostile. So it is whether it ducks that is asked of it, not whether it's in sight.
                ducked |= entManager.GetComponent<HTNComponent>(scavengers[0]).Blackboard.ContainsKey(DuckDueAtKey);
                controlDucked |= entManager.GetComponent<HTNComponent>(scavengers[1]).Blackboard.ContainsKey(DuckDueAtKey);
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(peakMeter, Is.GreaterThanOrEqualTo(pinThreshold), "shot at, the scavenger should be pinned");
            Assert.That(controlPeakMeter, Is.Zero, "the control, not shot at, should not be");
            Assert.That(hiddenSamples, Is.GreaterThan(0), "the pinned scavenger should have got out of its shooter's sight");
            // A sample is four ticks: the scavenger waits in cover for seconds, not a flicker round a corner.
            Assert.That(longestHiddenStreak, Is.GreaterThanOrEqualTo(PinnedHiddenStreak), "and stayed out of sight for a while");
            Assert.That(ducked, "by ducking");
            Assert.That(controlDucked, Is.False, "the control scavenger should never have ducked");
        });
    }

    /// <summary>
    ///     Swaps what the scavenger holds for <see cref="PreciseRifle"/>.
    /// </summary>
    private void GivePreciseRifle(EntityUid scavengerUid)
    {
        var entManager = Server.EntMan;
        Assert.That(entManager.System<SharedGunSystem>().TryGetGun(scavengerUid, out var oldGun), "the scavenger should hold a gun");
        entManager.DeleteEntity(oldGun.Owner);
        var rifleUid = entManager.SpawnAtPosition(PreciseRifle, entManager.GetComponent<TransformComponent>(scavengerUid).Coordinates);
        Assert.That(entManager.System<SharedHandsSystem>().TryPickupAnyHand(scavengerUid, rifleUid), "the scavenger should take the rifle");
    }

    /// <summary>
    ///     The mean of the later half of the samples, once the scavenger has settled: one sample is a strafe step either way.
    /// </summary>
    private static float SettledMean(List<float> samples)
    {
        var sum = 0f;
        for (var i = samples.Count / 2; i < samples.Count; i++)
        {
            sum += samples[i];
        }

        return sum / (samples.Count - samples.Count / 2);
    }

    [Test]
    public async Task TestScavengerKeepsAStandOffDistance()
    {
        IgnoreWithoutModule();

        var maxFiringDistance = PrototypeBlackboardFloat(MaxFiringDistanceKey);
        var rangedRange = PrototypeBlackboardFloat("RangedRange");
        var (gridUid, _) = await MakeOpenGrid(new Vector2i(-8, -70), new Vector2i(24, 8));
        EntityUid tooCloseHostile = default, tooCloseScavenger = default;
        EntityUid controlHostile = default, controlScavenger = default;
        EntityUid farHostile = default, farScavenger = default;

        // Three scavengers a long way apart, each with a hostile in plain sight. The first two hold a precise rifle, which
        //      unchecked keeps a shooter well beyond its range: only the cap holds the first back, and the second, its cap
        //      taken away, is the control that shows the cap is what does. The third, with its own gun, starts just beyond the
        //      range it shoots from, and never counts as on its own, as one that does never closes in (KsNpcSoloSystem). No real
        //      company: it circles the hostile, and would leave a companion behind.
        await Server.WaitAssertion(() =>
        {
            tooCloseHostile = SpawnHostile(gridUid, 0.5f, 0.5f);
            tooCloseScavenger = SpawnScavenger(gridUid, 0.5f + maxFiringDistance - 2f, 0.5f);
            GivePreciseRifle(tooCloseScavenger);

            controlHostile = SpawnHostile(gridUid, 0.5f, -30.5f);
            controlScavenger = SpawnScavenger(gridUid, 0.5f + maxFiringDistance - 2f, -30.5f);
            GivePreciseRifle(controlScavenger);
            Assert.That(Server.EntMan.GetComponent<HTNComponent>(controlScavenger).Blackboard.Remove<float>(MaxFiringDistanceKey), "the control's cap should be removable");

            farHostile = SpawnHostile(gridUid, 0.5f, -60.5f);
            farScavenger = SpawnScavenger(gridUid, 0.5f + rangedRange + 0.9f, -60.5f);
#pragma warning disable RA0002 // set up as a prototype would
            Server.EntMan.GetComponent<KsNpcFairnessComponent>(farScavenger).Solo = null;
#pragma warning restore RA0002
        });

        var tooCloseStart = DistanceBetween(tooCloseScavenger, tooCloseHostile);
        var farStart = DistanceBetween(farScavenger, farHostile);
        var tooCloseClosest = tooCloseStart;
        var tooCloseSamples = new List<float>();
        var controlSamples = new List<float>();
        var farSamples = new List<float>();

        for (var tick = 0; tick < 360; tick += 4)
        {
            await Pair.RunTicksSync(4);
            await Server.WaitPost(() =>
            {
                var distance = DistanceBetween(tooCloseScavenger, tooCloseHostile);
                tooCloseClosest = System.Math.Min(tooCloseClosest, distance);
                tooCloseSamples.Add(distance);
                controlSamples.Add(DistanceBetween(controlScavenger, controlHostile));
                farSamples.Add(DistanceBetween(farScavenger, farHostile));
            });
        }

        var farEnd = 0f;
        await Server.WaitAssertion(() =>
        {
            AssertInCompany(farScavenger);
            farEnd = DistanceBetween(farScavenger, farHostile);
        });

        var tooCloseSettled = SettledMean(tooCloseSamples);
        // The uncapped control backs right out of sight, loses the hostile and then goes to look where it was last seen, so its
        //      mean no longer settles: how far the rifle kept it back is the furthest it got.
        var controlFurthest = controlSamples.Max();
        // Halfway from the cap to the range: the capped scavenger settles at its cap, the uncapped one past its range.
        var standOffBound = (maxFiringDistance + rangedRange) / 2f;
        // Running up to the hostile would take it well inside the stand-off, not a strafe step off it: the closest it came once
        //      settled, with a margin of two tiles (the strafe and the planning budget, which is wall-clock, move it a little).
        var farClosestSettled = farSamples.Skip(farSamples.Count / 2).Min();

        Assert.Multiple(() =>
        {
            Assert.That(tooCloseClosest, Is.GreaterThan(tooCloseStart - 0.25f), "a hostile too near should never be walked up to");
            Assert.That(tooCloseSettled, Is.GreaterThanOrEqualTo(tooCloseStart + 1f), "the scavenger should have backed off it");
            Assert.That(tooCloseSettled, Is.LessThanOrEqualTo(standOffBound), "but only back to the stand-off, not as far as the gun's ideal");
            Assert.That(controlFurthest, Is.GreaterThanOrEqualTo(rangedRange), "precondition: without the cap, the rifle keeps the control back past its range");
            Assert.That(farEnd, Is.LessThanOrEqualTo(rangedRange + 0.25f), "past its range, it should close to where it shoots from");
            Assert.That(farEnd, Is.LessThan(farStart), "and no further than that, it has a line of fire");
            Assert.That(farClosestSettled, Is.GreaterThanOrEqualTo(maxFiringDistance - 2f), $"it shoots from a stand-off, it does not close in (settled samples: {string.Join(", ", farSamples.Skip(farSamples.Count / 2).Select(sample => sample.ToString("0.00")))})");
        });
    }

    /// <summary>
    ///     Asserts that the scavenger is in company: one always on its own holds back by itself (<see cref="KsNpcSoloSystem"/>),
    ///         and would hide a scavenger that does not hold or keep its distance.
    /// </summary>
    private void AssertInCompany(EntityUid scavengerUid)
    {
        Assert.That(Server.EntMan.System<KsNpcSoloSystem>().IsSolo(scavengerUid), Is.False, "precondition: the scavenger has company");
    }

    /// <summary>
    ///     How the scavenger knows of the hostile now, or null if it doesn't.
    /// </summary>
    private NpcContactState? ContactState(EntityUid scavengerUid, EntityUid hostileUid)
    {
        return Server.EntMan.System<NpcPerceptionSystem>().TryGetContact(scavengerUid, hostileUid, out var contact) ? contact.State : null;
    }

    /// <summary>
    ///     A scavenger that has seen its hostile and then lost it behind a wall holds for a while, knowing it lost it,
    ///         rather than walking after it.
    /// </summary>
    [Test]
    public async Task TestScavengerHoldsAfterLosingSightInsteadOfChasing()
    {
        IgnoreWithoutModule();

        var entManager = Server.EntMan;
        var transformSystem = entManager.System<SharedTransformSystem>();
        var (gridUid, _) = await MakeOpenGrid(new Vector2i(-8, -8), new Vector2i(24, 8));
        EntityUid hostileUid = default, scavengerUid = default;

        // A wall between the two once the hostile steps behind it.
        await Server.WaitPost(() =>
        {
            for (var y = -6; y <= 6; y++)
                entManager.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(12.5f, y + 0.5f)));

            hostileUid = SpawnHostile(gridUid, 11.5f, 0.5f);
            scavengerUid = SpawnScavenger(gridUid, 5.5f, 0.5f);
            // In company: one always on its own stays and watches for a hostile lost this far off whether it holds or not (KsNpcSoloSystem).
            SpawnScavenger(gridUid, 5.5f, 3.5f);
        });

        await Pair.RunTicksSync(90);

        // Seen for a while, then gone: moved behind the wall (the scavenger sees it no longer).
        await Server.WaitAssertion(() =>
        {
            Assert.That(ContactState(scavengerUid, hostileUid), Is.EqualTo(NpcContactState.Visible), "precondition: the scavenger sees the hostile in the open");
            AssertInCompany(scavengerUid);
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, new Vector2(13.9f, 0.5f)));
        });

        // The scavenger is perhaps in the middle of a step when the hostile goes, and takes a moment to notice and plan again
        //      (the planning budget is wall-clock, so a loaded machine takes longer): that step is not what is being asked about.
        //      After it, and while the hold lasts (a lost contact up to four seconds old, in the HTN), it must stand still: a
        //      chase would keep walking at its speed, a search only starts when the hold is over.
        await Pair.RunTicksSync(30); // one second
        var positionWhenSettled = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            Assert.That(ContactState(scavengerUid, hostileUid), Is.EqualTo(NpcContactState.Lost), "precondition: a second behind the wall, the hostile is a lost contact");
            positionWhenSettled = transformSystem.GetWorldPosition(scavengerUid);
        });

        await Pair.RunTicksSync(45); // a second and a half more: well inside the hold
        var advancedWhileHolding = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(ContactState(scavengerUid, hostileUid), Is.EqualTo(NpcContactState.Lost), "precondition: the hostile stayed a lost contact through the hold");
            advancedWhileHolding = transformSystem.GetWorldPosition(scavengerUid).X - positionWhenSettled.X;
        });

        Assert.That(advancedWhileHolding, Is.LessThan(0.5f), "just after losing sight the scavenger should not advance on where the hostile went");
    }

    /// <summary>
    ///     A scavenger that has lost its hostile behind a wall, once its hold is over, walks to where the hostile was last seen
    ///         and not to where it is now: the hostile is moved to the far side of the wall, out of the scavenger's reach but
    ///         inside its vision, as it goes. Sampled up to a generous cap, the scavenger must get to the last-seen spot, and
    ///         not to the wall's other side first. Where it wanders after that is not looked at: now and then that is round the
    ///         wall's end, by chance. (Today's chase does not follow a hidden target: after the hold nothing is
    ///         chased, and the scavenger had gone back to idling, so this fails without the search.)
    /// </summary>
    [Test]
    public async Task TestScavengerSearchesWhereTheHostileWasLastSeen()
    {
        IgnoreWithoutModule();

        var entManager = Server.EntMan;
        var transformSystem = entManager.System<SharedTransformSystem>();
        var (gridUid, _) = await MakeOpenGrid(new Vector2i(-8, -10), new Vector2i(24, 10));
        EntityUid hostileUid = default, scavengerUid = default;

        const float wallX = 12.5f;
        await Server.WaitPost(() =>
        {
            for (var y = -8; y <= 8; y++)
                entManager.SpawnAttachedTo(WallPrototype, new EntityCoordinates(gridUid, new Vector2(wallX, y + 0.5f)));

            hostileUid = SpawnHostile(gridUid, 11.5f, 0.5f);
            scavengerUid = SpawnScavenger(gridUid, 2.5f, 0.5f);
            // In company: one always on its own checks only a last-seen spot that is near, and watches for a far one (KsNpcSoloSystem).
            SpawnScavenger(gridUid, 2.5f, 3.5f);
        });

        await RunSeconds(3);

        var lastSeen = new Vector2(11.5f, 0.5f);
        var laterSpot = new Vector2(14.5f, -3.5f);
        const float reachedDistance = 1f;
        await Server.WaitAssertion(() =>
        {
            Assert.That((transformSystem.GetWorldPosition(scavengerUid) - lastSeen).Length(), Is.GreaterThan(reachedDistance + 3f),
                "setup: the scavenger should have a way to go to the last-seen spot");
            transformSystem.SetCoordinates(hostileUid, new EntityCoordinates(gridUid, laterSpot));
        });

        var closestToLastSeen = float.MaxValue;
        var crossed = false;
        for (var second = 0; second < 30 && !crossed && closestToLastSeen > reachedDistance; second++)
        {
            await RunSeconds(1);
            await Server.WaitPost(() =>
            {
                var position = transformSystem.GetWorldPosition(scavengerUid);
                closestToLastSeen = Math.Min(closestToLastSeen, (position - lastSeen).Length());
                crossed = position.X > wallX;
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(crossed, Is.False, "it should not go round the wall to where the hostile is now");
            Assert.That(closestToLastSeen, Is.LessThanOrEqualTo(reachedDistance), "it should go and look where the hostile was last seen");
        });
    }

    [Test]
    public async Task TestScavengerReloadsFromItsBackpackBeforeAnyCharge()
    {
        IgnoreWithoutModule();

        var entManager = Server.EntMan;
        var gunSystem = entManager.System<SharedGunSystem>();
        var containerSystem = entManager.System<SharedContainerSystem>();
        var rangedRange = PrototypeBlackboardFloat("RangedRange");
        var (gridUid, _) = await MakeOpenGrid(new Vector2i(-8, -8), new Vector2i(24, 8));
        EntityUid hostileUid = default, scavengerUid = default, gunUid = default;

        await Server.WaitPost(() =>
        {
            hostileUid = SpawnHostile(gridUid, 0.5f, 0.5f);
            scavengerUid = SpawnScavenger(gridUid, 6.5f, 0.5f);
        });

        // Empty gun: nothing in the magazine, nothing chambered. The backpack's spare magazines are as spawned.
        await Server.WaitPost(() =>
        {
            Assert.That(gunSystem.TryGetGun(scavengerUid, out var gun), "the scavenger should hold a gun");
            gunUid = gun.Owner;

            Assert.That(containerSystem.TryGetContainer(gunUid, MagazineSlotId, out var magazineContainer), "the gun should take a magazine");
            foreach (var magazineUid in magazineContainer!.ContainedEntities)
            {
                if (!entManager.TryGetComponent(magazineUid, out BallisticAmmoProviderComponent? ammoProvider))
                    continue;

                gunSystem.SetBallisticUnspawned((magazineUid, ammoProvider), 0);
                foreach (var roundUid in new List<EntityUid>(ammoProvider.Container.ContainedEntities))
                    entManager.DeleteEntity(roundUid);
            }

            if (containerSystem.TryGetContainer(gunUid, ChamberSlotId, out var chamberContainer))
            {
                foreach (var roundUid in new List<EntityUid>(chamberContainer.ContainedEntities))
                    entManager.DeleteEntity(roundUid);
            }

            var emptyEv = new GetAmmoCountEvent();
            entManager.EventBus.RaiseLocalEvent(gunUid, ref emptyEv);
            Assert.That(emptyEv.Count, Is.Zero, "the setup should have emptied the gun");
        });

        var closest = float.MaxValue;
        var rounds = 0;
        for (var tick = 0; tick < 240 && rounds == 0; tick += 4)
        {
            await Pair.RunTicksSync(4);
            await Server.WaitPost(() =>
            {
                closest = System.Math.Min(closest, DistanceBetween(scavengerUid, hostileUid));
                var ammoEv = new GetAmmoCountEvent();
                entManager.EventBus.RaiseLocalEvent(gunUid, ref ammoEv);
                rounds = ammoEv.Count;
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(rounds, Is.GreaterThan(0), "the scavenger should have loaded a spare magazine");
            Assert.That(closest, Is.GreaterThan(rangedRange - 4f), "and have done it where it stood, not after charging the hostile");
        });
    }
}
