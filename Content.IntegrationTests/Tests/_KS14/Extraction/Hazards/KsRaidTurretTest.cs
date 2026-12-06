#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared.Damage.Components;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     The raid turret and its console: whom a turret shoots in each mode, that off means no work at all, that the
///         console sets every turret on it (and only works with power), that rogue is final, and that a lost turret
///         leaves the list. Mechanism tests on their own turret, console and factions.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedKsRaidTurretSystem))]
public sealed class KsRaidTurretTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _turretPrototype = "KsRaidTurretTestTurret";
    private readonly EntProtoId _consolePrototype = "KsRaidTurretTestConsole";
    private readonly EntProtoId _garrisonMobPrototype = "KsRaidTurretTestGarrisonMob";
    private readonly EntProtoId _intruderMobPrototype = "KsRaidTurretTestIntruderMob";
    private readonly EntProtoId _humanPrototype = "MobHuman";

    /// <summary>
    ///     How long a fight may take to happen, or to not happen; waits end as soon as what they wait for does.
    /// </summary>
    private const float WaitCapSeconds = 20f;

    private const float QuietSeconds = 4f;

    private EntityUid _gridUid;

    [SetUp]
    public async Task SetUpGrid()
    {
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-6, -6), new Vector2i(12, 6)).Owner;
            GiveGravity(SEntMan, _gridUid);
        });
    }

    [Test]
    public async Task ArmedShootsIntruderNotGarrison()
    {
        EntityUid intruderUid = default, garrisonUid = default;
        await Server.WaitPost(() =>
        {
            SpawnAt(SEntMan, _turretPrototype, _gridUid, 0, 0);
            intruderUid = SpawnAt(SEntMan, _intruderMobPrototype, _gridUid, 5, 0);
            garrisonUid = SpawnAt(SEntMan, _garrisonMobPrototype, _gridUid, 3, 3);
        });

        Assert.That(await WaitForDamage(intruderUid, WaitCapSeconds), Is.True, "an armed turret should shoot an intruder");
        await RunSeconds(QuietSeconds);
        Assert.That(IsDamaged(garrisonUid), Is.False, "an armed turret should spare the garrison");
    }

    [Test]
    public async Task OffNeverFires()
    {
        var (turretUids, consoleUid) = await SpawnLinked(1);
        EntityUid intruderUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedKsRaidTurretSystem>().SetMode((consoleUid, SComp<KsRaidTurretConsoleComponent>(consoleUid)), KsRaidTurretMode.Off);
            intruderUid = SpawnAt(SEntMan, _intruderMobPrototype, _gridUid, 5, 0);
        });

        // Whatever wakes it (a raid starting, an EMP running out) it still does no work.
        await RunSeconds(1f);
        await Server.WaitPost(() => SEntMan.System<NPCSystem>().WakeNPC(turretUids.Single()));
        await RunSeconds(QuietSeconds);

        Assert.That(IsDamaged(intruderUid), Is.False, "a turret that is off should never fire");
    }

    [Test]
    public async Task RogueShootsEveryone()
    {
        var (_, consoleUid) = await SpawnLinked(1);
        EntityUid garrisonUid = default;
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedKsRaidTurretSystem>().SetMode((consoleUid, SComp<KsRaidTurretConsoleComponent>(consoleUid)), KsRaidTurretMode.Rogue);
            garrisonUid = SpawnAt(SEntMan, _garrisonMobPrototype, _gridUid, 5, 0);
        });

        Assert.That(await WaitForDamage(garrisonUid, WaitCapSeconds), Is.True, "a rogue turret should shoot the garrison too");
    }

    [Test]
    public async Task ConsoleSetsEveryTurret()
    {
        var (turretUids, consoleUid) = await SpawnLinked(2);
        EntityUid userUid = default;
        await Server.WaitPost(() => userUid = SpawnAt(SEntMan, _humanPrototype, _gridUid, 3, 5));

        var delaySeconds = (float) SComp<KsRaidTurretConsoleComponent>(consoleUid).ToggleDelay.TotalSeconds;

        await Server.WaitPost(() => Activate(userUid, consoleUid));
        await RunSeconds(delaySeconds / 2f);
        AssertTurrets(turretUids, KsRaidTurretMode.Armed, "before the do-after ends, nothing should change");

        await RunSeconds(delaySeconds);
        AssertTurrets(turretUids, KsRaidTurretMode.Off, "after the do-after, every turret should be off");
        AssertConsole(consoleUid, KsRaidTurretMode.Off);

        await Server.WaitPost(() => Activate(userUid, consoleUid));
        await RunSeconds(delaySeconds * 2f);
        AssertTurrets(turretUids, KsRaidTurretMode.Armed, "using it again should arm every turret");
        AssertConsole(consoleUid, KsRaidTurretMode.Armed);
    }

    [Test]
    public async Task RogueIsFinal()
    {
        var (turretUids, consoleUid) = await SpawnLinked(2);
        EntityUid userUid = default;
        await Server.WaitPost(() => userUid = SpawnAt(SEntMan, _humanPrototype, _gridUid, 3, 5));

        var rogueSeconds = (float) SComp<KsRaidTurretConsoleComponent>(consoleUid).RogueDelay.TotalSeconds;
        var toggleSeconds = (float) SComp<KsRaidTurretConsoleComponent>(consoleUid).ToggleDelay.TotalSeconds;

        await Server.WaitPost(() => StartRogue(userUid, consoleUid));
        await RunSeconds(rogueSeconds + 1f);
        AssertTurrets(turretUids, KsRaidTurretMode.Rogue, "the verb should send every turret rogue");

        await Server.WaitPost(() => Activate(userUid, consoleUid));
        await RunSeconds(toggleSeconds * 2f);
        AssertTurrets(turretUids, KsRaidTurretMode.Rogue, "rogue should not be undone");
        Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Mode, Is.EqualTo(KsRaidTurretMode.Rogue));
    }

    [Test]
    public async Task DarkConsoleDoesNothing()
    {
        var (turretUids, consoleUid) = await SpawnLinked(1, powered: false);
        EntityUid userUid = default;
        await Server.WaitPost(() => userUid = SpawnAt(SEntMan, _humanPrototype, _gridUid, 3, 5));

        var toggleSeconds = (float) SComp<KsRaidTurretConsoleComponent>(consoleUid).ToggleDelay.TotalSeconds;

        await RunSeconds(0.5f);
        await Server.WaitPost(() => Activate(userUid, consoleUid));
        await RunSeconds(toggleSeconds * 2f);
        AssertTurrets(turretUids, KsRaidTurretMode.Armed, "a dark console should change nothing");
        Assert.That(SEntMan.HasComponent<ActiveDoAfterComponent>(userUid), Is.False, "a dark console should not make anyone wait");
        await Server.WaitAssertion(() => Assert.That(Verbs(userUid, consoleUid), Is.Empty, "a dark console should offer no override"));

        // Power back: it works again, and the turrets kept their mode across the dark.
        await Server.WaitPost(() => SEntMan.System<Content.Shared.Power.EntitySystems.SharedPowerReceiverSystem>().SetNeedsPower(consoleUid, false));
        await RunSeconds(0.5f);
        await Server.WaitPost(() => Activate(userUid, consoleUid));
        await RunSeconds(toggleSeconds * 2f);
        AssertTurrets(turretUids, KsRaidTurretMode.Off, "a console with power should work");
    }

    [Test]
    public async Task LostTurretLeavesTheList()
    {
        var (turretUids, consoleUid) = await SpawnLinked(3);
        await Server.WaitPost(() => SEntMan.DeleteEntity(turretUids[0]));
        await RunSeconds(0.2f);

        await Server.WaitPost(() =>
            SEntMan.System<SharedKsRaidTurretSystem>().SetMode((consoleUid, SComp<KsRaidTurretConsoleComponent>(consoleUid)), KsRaidTurretMode.Off));

        Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Turrets, Does.Not.Contain(turretUids[0]), "a lost turret should leave the list");
        AssertTurrets(turretUids.Skip(1).ToList(), KsRaidTurretMode.Off, "the others should still change");
    }

    /// <summary>
    ///     The link between a console and its turrets cannot be broken from one end through VV: a write to either end is
    ///         refused, and both ends still name each other.
    /// </summary>
    [Test]
    public async Task LinkIsNotWritableThroughVv()
    {
        var (turretUids, consoleUid) = await SpawnLinked(2);
        var consoleHost = Server.ResolveDependency<Robust.Shared.Console.IConsoleHost>();
        await Server.WaitPost(() =>
        {
            consoleHost.ExecuteCommand($"vvwrite /entity/{turretUids[0].Id}/KsRaidTurret/Console null");
            consoleHost.ExecuteCommand($"vvwrite /entity/{consoleUid.Id}/KsRaidTurretConsole/Turrets null");
        });

        await RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<KsRaidTurretComponent>(turretUids[0]).Console, Is.EqualTo(consoleUid), "the turret's console was written through VV");
            Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Turrets, Is.EquivalentTo(turretUids), "the console's turrets were written through VV");
        });
    }

    /// <summary>
    ///     A powered console with the given number of turrets linked to it, well away from the fights.
    /// </summary>
    private async Task<(List<EntityUid> Turrets, EntityUid Console)> SpawnLinked(int count, bool powered = true)
    {
        var turretUids = new List<EntityUid>();
        EntityUid consoleUid = default;
        await Server.WaitPost(() =>
        {
            consoleUid = SpawnAt(SEntMan, _consolePrototype, _gridUid, 3, 6);
            if (powered)
                SEntMan.System<Content.Shared.Power.EntitySystems.SharedPowerReceiverSystem>().SetNeedsPower(consoleUid, false);

            for (var i = 0; i < count; i++)
            {
                var turretUid = SpawnAt(SEntMan, _turretPrototype, _gridUid, i == 0 ? 0 : -1 - i, 0);
                SEntMan.System<SharedKsRaidTurretSystem>().Link(
                    (consoleUid, SComp<KsRaidTurretConsoleComponent>(consoleUid)),
                    (turretUid, SComp<KsRaidTurretComponent>(turretUid)));
                turretUids.Add(turretUid);
            }
        });

        await RunSeconds(0.5f);
        return (turretUids, consoleUid);
    }

    private void Activate(EntityUid userUid, EntityUid consoleUid)
    {
        SEntMan.System<SharedInteractionSystem>().InteractionActivate(userUid, consoleUid);
    }

    private void StartRogue(EntityUid userUid, EntityUid consoleUid)
    {
        var verb = Verbs(userUid, consoleUid).SingleOrDefault();
        Assert.That(verb, Is.Not.Null, "the console should offer the override");
        verb!.Act?.Invoke();
    }

    private List<AlternativeVerb> Verbs(EntityUid userUid, EntityUid consoleUid)
    {
        return SEntMan.System<SharedVerbSystem>()
            .GetLocalVerbs(consoleUid, userUid, typeof(AlternativeVerb))
            .OfType<AlternativeVerb>()
            .Where(verb => verb.Text == Robust.Shared.Localization.Loc.GetString(SComp<KsRaidTurretConsoleComponent>(consoleUid).RogueVerb))
            .ToList();
    }

    private void AssertTurrets(List<EntityUid> turretUids, KsRaidTurretMode mode, string message)
    {
        foreach (var turretUid in turretUids)
        {
            var turretComponent = SComp<KsRaidTurretComponent>(turretUid);
            Assert.That(turretComponent.Mode, Is.EqualTo(mode), message);

            var light = SComp<Robust.Server.GameObjects.PointLightComponent>(turretUid);
            Assert.That(light.Enabled, Is.EqualTo(mode != KsRaidTurretMode.Off), $"{message}: lamp");

            if (mode != KsRaidTurretMode.Off)
            {
                var expected = mode == KsRaidTurretMode.Rogue ? turretComponent.RogueColor : turretComponent.ArmedColor;
                Assert.That(light.Color, Is.EqualTo(expected), $"{message}: lamp colour");
            }
        }
    }

    private void AssertConsole(EntityUid consoleUid, KsRaidTurretMode mode)
    {
        Assert.That(SComp<KsRaidTurretConsoleComponent>(consoleUid).Mode, Is.EqualTo(mode));
        Assert.That(
            SEntMan.System<SharedAppearanceSystem>().TryGetData<KsRaidTurretMode>(consoleUid, KsRaidTurretConsoleVisuals.Mode, out var shown),
            Is.True);
        Assert.That(shown, Is.EqualTo(mode), "the screen should show the mode");
    }

    private bool IsDamaged(EntityUid uid)
    {
        return (float) SEntMan.System<Content.Shared.Damage.Systems.DamageableSystem>().GetTotalDamage(uid) > 0f;
    }

    private async Task<bool> WaitForDamage(EntityUid uid, float capSeconds)
    {
        var steps = (int) (capSeconds * 2f);
        for (var i = 0; i < steps; i++)
        {
            if (IsDamaged(uid))
                return true;

            await RunSeconds(0.5f);
        }

        return IsDamaged(uid);
    }
}
