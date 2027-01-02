using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Alligators;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.Flood.Swarm;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Speech.Components;
using Content.Shared._KS14.Flood.Swarm;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Actions;
using Content.Shared.Atmos.Components;
using Content.Shared.Cuffs;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Devour.Components;
using Content.Shared.Ensnaring;
using Content.Shared.Ensnaring.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.NameModifier.EntitySystems;
using Content.Shared.Roles;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System.Collections.Generic;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// What carries over when one Flood body is spent, replaced or removed.
/// </summary>
[TestFixture]
public sealed class KsFloodBodyTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId Infector = "KsTestFloodInfector";
    private readonly EntProtoId Combat = "KsTestFloodCombat";
    private readonly EntProtoId Stalker = "KsTestFloodStalker";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";
    private static readonly EntProtoId Growth = "KsFloodGrowth";
    private static readonly EntProtoId Wall = "KsFloodWall";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId SlimePerson = "MobSlimePerson";
    private static readonly EntProtoId Dragon = "MobDragon";
    private static readonly EntProtoId Alligator = "KsMobSpaceAlligator";
    private static readonly EntProtoId Pen = "Pen";
    private static readonly EntProtoId Handcuffs = "Handcuffs";
    private static readonly EntProtoId Bola = "Bola";

    private Entity<MindComponent> GiveMind(EntityUid uid)
    {
        var minds = SEntMan.System<SharedMindSystem>();
        var mind = minds.CreateMind(null);
        minds.TransferTo(mind, uid, mind: mind);
        return mind;
    }

    private EntityUid FindForm(EntityUid exceptUid)
    {
        var query = SEntMan.EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if (uid != exceptUid && formComponent.Form != KsFloodFormKind.Infector && !SEntMan.IsQueuedForDeletion(uid))
                return uid;
        }

        Assert.Fail("No new Flood form was made.");
        return default;
    }

    /// <summary>
    /// Has a combat form take an evolve action, and returns the body that it made.
    /// </summary>
    private EntityUid Evolve(EntityUid uid, EntProtoId prototype)
    {
        var previous = FormUids();
        var ev = new KsFloodEvolveActionEvent
        {
            Performer = uid,
            Prototype = prototype,
        };
        SEntMan.EventBus.RaiseLocalEvent(uid, ev);
        Assert.That(ev.Handled, Is.True);
        return FormUids().Except(previous).Single();
    }

    private List<EntityUid> FormUids()
    {
        var uids = new List<EntityUid>();
        var query = SEntMan.EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out _))
            uids.Add(uid);

        return uids;
    }

    // Room in the hive for every form these make, whatever its cap is tuned to.
    [SetUp]
    public async Task MakeRoomInTheHive()
    {
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // No setter.
            SEntMan.System<KsFloodHiveSystem>().EnsureHive().Comp.PopulationCap = 10;
#pragma warning restore RA0002
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LastInfectorsPlayerTakesTheNewBody(bool reanimate)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var infectorUid = SSpawnAtPosition(Infector, map.GridCoords);
            var mind = GiveMind(infectorUid);
            var corpseUid = SSpawnAtPosition(reanimate ? Combat : Human, map.GridCoords);
            SEntMan.System<MobStateSystem>().ChangeMobState(corpseUid, MobState.Dead);
            Consume(infectorUid, corpseUid, reanimate);

            Assert.That(mind.Comp.OwnedEntity, Is.EqualTo(FindForm(corpseUid)),
                "The infector's player was left without a body.");
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SwarmSpendsOneMember(bool reanimate)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var thresholds = SEntMan.System<MobThresholdSystem>();
            var infectorUid = SSpawnAtPosition(Infector, map.GridCoords);
            var unitHealth = thresholds.GetThresholdForState(infectorUid, MobState.Dead);
#pragma warning disable RA0002 // A merged swarm, without waiting for one to form.
            SComp<KsFloodSwarmComponent>(infectorUid).Members = 3;
#pragma warning restore RA0002
            thresholds.SetMobStateThreshold(infectorUid, unitHealth * 3, MobState.Dead);
            var mind = GiveMind(infectorUid);
            var corpseUid = SSpawnAtPosition(reanimate ? Combat : Human, map.GridCoords);
            SEntMan.System<MobStateSystem>().ChangeMobState(corpseUid, MobState.Dead);
            Consume(infectorUid, corpseUid, reanimate);

            Assert.That(SEntMan.IsQueuedForDeletion(infectorUid), Is.False, "The whole swarm was used up.");
            Assert.That(SComp<KsFloodSwarmComponent>(infectorUid).Members, Is.EqualTo(2));
            Assert.That(thresholds.GetThresholdForState(infectorUid, MobState.Dead), Is.EqualTo(unitHealth * 2));
            Assert.That(mind.Comp.OwnedEntity, Is.EqualTo(infectorUid), "The player left a swarm that lives on.");

            // A conversion's pause is set by the latch that leads to it.
            if (reanimate)
            {
                Assert.That(SComp<KsFloodInfectorComponent>(infectorUid).NextBite,
                    Is.GreaterThan(Server.ResolveDependency<IGameTiming>().CurTime),
                    "What was left of the swarm did not pause.");
            }
        });
    }

    [Test]
    public async Task ConvertedPlayerKeepsTheirBody()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var infectorUid = SSpawnAtPosition(Infector, map.GridCoords);
            var infectorMind = GiveMind(infectorUid);
            var hostUid = SSpawnAtPosition(Human, map.GridCoords);
            var hostMind = GiveMind(hostUid);
            Consume(infectorUid, hostUid, reanimate: false);

            var formUid = FindForm(hostUid);
            Assert.That(hostMind.Comp.OwnedEntity, Is.EqualTo(formUid), "The host's player lost their body.");
            Assert.That(infectorMind.Comp.OwnedEntity, Is.Not.EqualTo(formUid));
        });
    }

    /// <summary>
    /// Everything put into a host by game systems comes out of it, instead of going with the old body.
    /// </summary>
    [Test]
    public async Task WhatIsInsideAHostIsDropped()
    {
        var map = await Pair.CreateTestMap();
        var inside = new Dictionary<string, EntityUid>();
        await Server.WaitAssertion(() =>
        {
            var containerSystem = SEntMan.System<SharedContainerSystem>();

            var slimeUid = SSpawnAtPosition(SlimePerson, map.GridCoords);
            var itemUid = SSpawnAtPosition(Pen, map.GridCoords);
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(slimeUid, itemUid, out _, playSound: false), Is.True);
            inside.Add("stored in a slime person", itemUid);

            var cuffsUid = SSpawnAtPosition(Handcuffs, map.GridCoords);
            var humanUid = SSpawnAtPosition(Human, map.GridCoords);
            Assert.That(SEntMan.System<SharedCuffableSystem>().TryAddNewCuffs(humanUid, humanUid, cuffsUid), Is.True);
            inside.Add("cuffs", cuffsUid);

            var snareUid = SSpawnAtPosition(Bola, map.GridCoords);
            Assert.That(SEntMan.System<SharedEnsnareableSystem>().TryEnsnare(humanUid, snareUid, SComp<EnsnaringComponent>(snareUid)), Is.True);
            inside.Add("snare", snareUid);

            var dragonUid = SSpawnAtPosition(Dragon, map.GridCoords);
            var eatenUid = SSpawnAtPosition(Human, map.GridCoords);
            Assert.That(containerSystem.Insert(eatenUid, SComp<DevourerComponent>(dragonUid).Stomach), Is.True);
            inside.Add("eaten by a dragon", eatenUid);

            var alligatorUid = SSpawnAtPosition(Alligator, map.GridCoords);
            var limbUid = SSpawnAtPosition(Pen, map.GridCoords);
            Assert.That(containerSystem.Insert(limbUid,
                containerSystem.EnsureContainer<Container>(alligatorUid, KsAlligatorSystem.StomachContainerId)), Is.True);
            inside.Add("eaten by an alligator", limbUid);

            foreach (var hostUid in new[] { slimeUid, humanUid, dragonUid, alligatorUid })
                Consume(SSpawnAtPosition(Infector, map.GridCoords), hostUid, reanimate: false);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var (name, uid) in inside)
                {
                    Assert.That(SEntMan.EntityExists(uid), Is.True, $"{name}: deleted with the old body");
                    if (SEntMan.EntityExists(uid))
                        Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityOrParentInContainer(uid), Is.False, $"{name}: not on the floor");
                }
            }
        });
    }

    private void Consume(EntityUid infectorUid, EntityUid corpseUid, bool reanimate)
    {
        if (!reanimate)
        {
            SEntMan.System<KsFloodConversionSystem>()
                .Convert((infectorUid, SComp<KsFloodInfectorComponent>(infectorUid)), corpseUid);
            return;
        }

        var ev = new KsFloodReanimateActionEvent { Performer = infectorUid };
        SEntMan.EventBus.RaiseLocalEvent(infectorUid, ev);
        Assert.That(ev.Handled, Is.True);
    }

    [TestCase("MobMonkey")]
    [TestCase("MobMonkeySyndicateAgent")]
    [TestCase("MobHuman")]
    public async Task MonkeysAreNotRecognisedByTheirAccent(string host)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hostUid = SSpawnAtPosition(host, map.GridCoords);
            // A monkey made sentient loses the accent, and a human can be cloned with it.
            var isMonkey = host != Human;
            Assert.That(SEntMan.HasComponent<MonkeyAccentComponent>(hostUid), Is.EqualTo(isMonkey));
            if (isMonkey)
                SEntMan.RemoveComponent<MonkeyAccentComponent>(hostUid);
            else
                SEntMan.AddComponent<MonkeyAccentComponent>(hostUid);

            var look = isMonkey ? SComp<KsFloodHostFormComponent>(hostUid).Look : new KsFloodLook();
            Assert.That(look, Is.Not.Null);
            Consume(SSpawnAtPosition(Infector, map.GridCoords), hostUid, reanimate: false);

            var formUid = FindForm(hostUid);
            var formLook = SComp<KsFloodLookComponent>(formUid).Look;
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(formUid).EntityPrototype?.ID, Is.EqualTo("KsFloodCombat"));
            Assert.That((formLook.Color, formLook.Scale), Is.EqualTo((look.Color, look.Scale)));
        });
    }

    [TestCase("MobObserver", true)]
    [TestCase("AdminObserver", false)]
    public async Task OnlyAnOrdinaryGhostIsBroughtIntoTheNewBody(string ghost, bool broughtBack)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var combatUid = SSpawnAtPosition(Combat, map.GridCoords);
            var mind = GiveMind(combatUid);
            var ghostUid = SSpawnAtPosition(ghost, map.GridCoords);
            SEntMan.System<SharedMindSystem>().Visit(mind, ghostUid, mind.Comp);
            SEntMan.System<SharedGhostSystem>().SetCanReturnToBody((ghostUid, SComp<GhostComponent>(ghostUid)), true);

            var stalkerUid = Evolve(combatUid, Stalker);

            Assert.That(mind.Comp.OwnedEntity, Is.EqualTo(stalkerUid));
            Assert.That(mind.Comp.VisitingEntity, broughtBack ? Is.Null : Is.EqualTo(ghostUid));
        });
    }

    private enum BodyChange { Evolve, Convert, Reanimate }

    [Test]
    public async Task ANewBodyStillBurns([Values] bool burning, [Values(0, 1, 2)] int change)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            const float stacks = 3f;
            var flammables = SEntMan.System<FlammableSystem>();
            var bodyChange = (BodyChange)change;
            var oldUid = SSpawnAtPosition(bodyChange == BodyChange.Convert ? Human : Combat, map.GridCoords);
            flammables.SetFireStacks(oldUid, stacks);
            if (burning)
                flammables.Ignite(oldUid, oldUid);
            Assert.That(SComp<FlammableComponent>(oldUid).OnFire, Is.EqualTo(burning));

            EntityUid newUid;
            if (bodyChange == BodyChange.Evolve)
            {
                newUid = Evolve(oldUid, Stalker);
            }
            else
            {
                SEntMan.System<MobStateSystem>().ChangeMobState(oldUid, MobState.Dead);
                Consume(SSpawnAtPosition(Infector, map.GridCoords), oldUid, bodyChange == BodyChange.Reanimate);
                newUid = FindForm(oldUid);
            }

            var flammableComponent = SComp<FlammableComponent>(newUid);
            Assert.That(flammableComponent.OnFire, Is.EqualTo(burning), "The new body put the fire out.");
            Assert.That(flammableComponent.FireStacks, Is.EqualTo(stacks));
        });
    }

    [Test]
    public async Task EvolvingKeepsNameHealthShareBonusAndSpentState()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var thresholds = SEntMan.System<MobThresholdSystem>();
            var damage = SEntMan.System<DamageableSystem>();
            var metaData = SEntMan.System<MetaDataSystem>();

            var hostUid = SSpawnAtPosition(Human, map.GridCoords);
            metaData.SetEntityName(hostUid, "Ivan");
            GiveMind(hostUid);
            Consume(SSpawnAtPosition(Infector, map.GridCoords), hostUid, reanimate: false);
            var combatUid = FindForm(hostUid);
            SEntMan.System<KsFloodFormSystem>().SetReanimated((combatUid, SComp<KsFloodFormComponent>(combatUid)), true);
            var health = thresholds.GetThresholdForState(combatUid, MobState.Dead);
            damage.SetDamage(combatUid, new DamageSpecifier { DamageDict = { ["Blunt"] = health * 0.5f } });

            var freshUid = SSpawnAtPosition(Stalker, map.GridCoords);
            var expected = thresholds.GetThresholdForState(freshUid, MobState.Dead) *
                           SComp<KsFloodFormComponent>(freshUid).ConvertedHealthMultiplier;
            var stalkerUid = Evolve(combatUid, Stalker);

            var formComponent = SComp<KsFloodFormComponent>(stalkerUid);
            var wounds = damage.GetPositiveDamage((stalkerUid, SComp<DamageableComponent>(stalkerUid))).GetTotal();
            using (Assert.EnterMultipleScope())
            {
                Assert.That(SEntMan.HasComponent<KsFloodSpentComponent>(stalkerUid), Is.True, "Evolving let the body be reanimated again.");
                Assert.That(SEntMan.System<NameModifierSystem>().GetBaseName(stalkerUid), Is.EqualTo("Ivan"));
                Assert.That(thresholds.GetThresholdForState(stalkerUid, MobState.Dead), Is.EqualTo(expected),
                    "The converted player's extra health was lost.");
                Assert.That((float)wounds, Is.EqualTo((float)expected * 0.5f).Within(0.1f), "Evolving healed.");
            }
        });
    }

    [Test]
    public async Task EvolvingStartsProductionOnCooldown()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var combatUid = SSpawnAtPosition(Combat, map.GridCoords);
            var constructorUid = Evolve(combatUid, Constructor);
            var actions = SEntMan.System<SharedActionsSystem>();
            var production = actions.GetActions(constructorUid)
                .Where(action => actions.GetEvent(action.Owner) is KsFloodSpawnActionEvent)
                .ToList();

            Assert.That(production, Is.Not.Empty);
            Assert.That(production.Select(action => actions.IsCooldownActive(action.Comp)), Is.All.True,
                "A newly evolved form could produce at once.");
            // An evolving body does not take the name of the form it is leaving.
            var names = SEntMan.System<NameModifierSystem>();
            Assert.That(names.GetBaseName(constructorUid), Is.Not.EqualTo(names.GetBaseName(combatUid)));
        });
    }

    [Test]
    public async Task RefusedNestLaysNoCarpet()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }

            var center = maps.GridTileToLocal(map.Grid, map.Grid.Comp, Vector2i.Zero);
            SSpawnAtPosition(Wall, center);
            var constructorUid = SSpawnAtPosition(Constructor, center);
            var ev = new KsFloodBuildActionEvent
            {
                Performer = constructorUid,
                Prototype = Growth.Id,
                CarpetAround = true,
                Target = center,
            };
            SEntMan.EventBus.RaiseLocalEvent(constructorUid, ev);

            Assert.That(ev.Handled, Is.False, "The refused nest still cost the cooldown.");
            Assert.That(SEntMan.Count<KsFloodCarpetComponent>(), Is.Zero);
        });
    }

    // A ghost role adds its mind roles only after moving the mind in, so the hive must not have granted one already.
    [Test]
    public async Task GhostTakingAFormGetsOneFloodRoleAndItsObjective()
    {
        var map = await Pair.CreateTestMap();
        Entity<MindComponent> mind = default;
        await Server.WaitPost(() =>
        {
            mind = GiveMind(SSpawnAtPosition(Combat, map.GridCoords));
            SEntMan.System<SharedRoleSystem>().MindAddRoles(mind, ["KsMindRoleFlood"], mind.Comp);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(mind.Comp.MindRoleContainer.ContainedEntities.Count(SEntMan.HasComponent<KsFloodRoleComponent>),
                Is.EqualTo(1));
            Assert.That(mind.Comp.Objectives, Has.Count.EqualTo(1));
        });
    }
}

// Losing an overseer locks the hive for the rest of the round, so these get a pair of their own.
[TestFixture]
public sealed class KsFloodOverseerRemovalTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Fresh = true };

    private static readonly EntProtoId Overseer = "KsFloodOverseer";
    private static readonly EntProtoId Constructor = "KsFloodConstructor";

    [Test]
    public async Task OverseerDeletedWhileAliveCostsTheHive()
    {
        var map = await Pair.CreateTestMap();
        EntityUid memberUid = default;
        await Server.WaitPost(() =>
        {
            var overseerUid = SSpawnAtPosition(Overseer, map.GridCoords);
            memberUid = SSpawnAtPosition(Constructor, map.GridCoords);
            SEntMan.DeleteEntity(overseerUid);
        });

        // The hive only reacts once the deletion has finished.
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsFloodHiveSystem>().TryGetHive(out _), Is.True);
            Assert.That(SComp<KsFloodFormComponent>(memberUid).Silenced, Is.True,
                "Removing the overseer without killing it cost the hive nothing.");
        });
    }
}
