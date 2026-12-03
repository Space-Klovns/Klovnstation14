#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Queries.Considerations;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Queries;
using Content.Shared.Humanoid.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the raid's NPCs are set up for a raid with no ambient light, and nobody else is. The raid NT paramilitary
///         see no further than they can aim; the scavengers need light to pick a target, in melee reach too, and take the dark
///         aim penalty; the stock operatives, the Field Commander's, and every other mob read the defaults as before. The module's
///         data is not static, so the YAML linter does not demand it of public checkouts; without the module the test is ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidDarkNpcTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _scavenger = "KsMobRaidFootsoldierPistol";
    private readonly EntProtoId _scavengerSmg = "KsMobRaidFootsoldierSmg";
    private readonly EntProtoId _stockFootsoldier = "MobSyndicateFootsoldier";
    private readonly ProtoId<RandomHumanoidSettingsPrototype> _raidOperative = "KsRaidOperativeNtArmedPistol";

    private IComponentFactory Factory => Server.ResolveDependency<IComponentFactory>();

    private void RequireModule()
    {
        if (!SProtoMan.HasIndex(_scavenger) || !SProtoMan.HasIndex(_raidOperative))
            Assert.Ignore("The raid's NPCs are module data and the module is not here.");
    }

    private NpcPerceptionComponent PerceptionOf(string settingsId)
    {
        var settings = SProtoMan.Index<RandomHumanoidSettingsPrototype>(settingsId);
        Assert.That(settings.Components, Is.Not.Null, settingsId);
        Assert.That(settings.Components!.TryGetValue(Factory.GetComponentName<NpcPerceptionComponent>(), out var entry), Is.True,
            $"{settingsId} has no NpcPerception");
        return (NpcPerceptionComponent) entry!.Component;
    }

    /// <summary>
    ///     The themes' NT paramilitary read minimumLightLevel at the dark aim level and cap dark tracking; everything else of the
    ///         perception is what the stock operative has (reaction time included).
    /// </summary>
    [Test]
    public void TestRaidOperativesSeeNoFurtherThanTheyCanAim()
    {
        RequireModule();

        foreach (var (raid, stock) in new[] { ("KsRaidOperativeNtArmedPistol", "KsOperativeNtArmedPistol"), ("KsRaidEliteOperativeNtArmedXL8", "KsEliteOperativeNtArmedXL8") })
        {
            var raidPerception = PerceptionOf(raid);
            var stockPerception = PerceptionOf(stock);

            Assert.Multiple(() =>
            {
                Assert.That(raidPerception.MinimumLightLevel, Is.EqualTo(raidPerception.DarkAimLightLevel), $"{raid}: seen means lit enough to aim");
                Assert.That(raidPerception.MaxDarkTrackTime, Is.Not.Null, $"{raid}: dark tracking is capped");
                Assert.That(raidPerception.ReactionTime, Is.EqualTo(stockPerception.ReactionTime), $"{raid} keeps the stock reaction time");
                Assert.That(raidPerception.DarkAimLightLevel, Is.EqualTo(stockPerception.DarkAimLightLevel));
            });
        }

        // And the themes use them.
        var raidSpawners = new List<string>();
        foreach (var theme in SProtoMan.EnumeratePrototypes<Content.Shared._KS14.Extraction.KsRaidThemePrototype>().Where(theme => !theme.ID.StartsWith("KsTest")))
        {
            foreach (var entry in theme.Zones.SelectMany(zone => zone.Npcs))
            {
                if (entry.Entity.Id.Contains("OperativeNt"))
                    raidSpawners.Add(entry.Entity.Id);
            }
        }

        Assert.That(raidSpawners, Is.Not.Empty);
        Assert.That(raidSpawners, Is.All.StartsWith("KsRaidSpawner"), "a theme places a stock NT spawner, which sees as the stock operative does");

        foreach (var id in raidSpawners.Distinct())
        {
            var spawner = SProtoMan.Index<EntityPrototype>(id);
            Assert.That(spawner.TryGetComponent<Content.Server.Humanoid.Components.RandomHumanoidSpawnerComponent>(out var component, Factory), Is.True, id);
            Assert.That(component!.SettingsPrototypeId?.Id, Does.StartWith("KsRaid"), $"{id} spawns a stock settings");
        }
    }

    /// <summary>
    ///     Defaults unchanged: the stock operatives, the Field Commander's, and the component's own, read what they always have.
    /// </summary>
    [Test]
    public void TestEveryoneElseKeepsTheDefaults()
    {
        RequireModule();

        var defaults = new NpcPerceptionComponent();
        Assert.Multiple(() =>
        {
            Assert.That(defaults.MinimumLightLevel, Is.EqualTo(0.03f));
            Assert.That(defaults.MaxDarkTrackTime, Is.Null, "no cap by default");
            Assert.That(defaults.TrackSpeed, Is.EqualTo(0.5f));
            Assert.That(defaults.DarkTrackTime, Is.EqualTo(TimeSpan.FromSeconds(2.5)));
            Assert.That(defaults.ProximityRange, Is.EqualTo(2.5f));
        });

        var stock = new List<string> { "KsOperativeNtArmedPistol", "KsEliteOperativeNtArmedXL8" };
        foreach (var settings in SProtoMan.EnumeratePrototypes<RandomHumanoidSettingsPrototype>())
        {
            if (settings.ID.StartsWith("KsFc") && !settings.Abstract)
                stock.Add(settings.ID);
        }

        Assert.That(stock.Count(id => id.StartsWith("KsFc")), Is.GreaterThan(0), "the Field Commander's operatives");

        foreach (var id in stock)
        {
            var settings = SProtoMan.Index<RandomHumanoidSettingsPrototype>(id);
            if (settings.Components == null || !settings.Components.ContainsKey(Factory.GetComponentName<NpcPerceptionComponent>()))
                continue;

            var perception = PerceptionOf(id);
            Assert.Multiple(() =>
            {
                Assert.That(perception.MinimumLightLevel, Is.EqualTo(defaults.MinimumLightLevel), id);
                Assert.That(perception.MaxDarkTrackTime, Is.Null, id);
                Assert.That(perception.ProximityRange, Is.EqualTo(defaults.ProximityRange), id);
            });
        }
    }

    /// <summary>
    ///     The scavengers run their own fight, whose target queries ask for light, in melee reach as well; turrets and the stock
    ///         mobs keep the stock queries.
    /// </summary>
    [Test]
    public void TestScavengersNeedLightAndAimBadly()
    {
        RequireModule();

        foreach (var id in new[] { _scavenger, _scavengerSmg })
        {
            var proto = SProtoMan.Index(id);
            Assert.That(proto.TryGetComponent<HTNComponent>(out var htn, Factory), Is.True, id.Id);
            Assert.That(htn!.RootTask.Task.Id, Is.EqualTo("KsRaidFootsoldierCompound"), $"{id.Id}: the fight that needs light");

            Assert.That(proto.TryGetComponent<NpcPerceptionComponent>(out var perception, Factory), Is.True, $"{id.Id}: no NpcPerception, so no dark aim");
            Assert.That(perception!.ProximityRange, Is.EqualTo(0f), $"{id.Id}: dark aim in melee reach too");
            Assert.That(perception.MinimumLightLevel, Is.EqualTo(perception.DarkAimLightLevel), id.Id);
        }

        foreach (var queryId in new[] { "KsRaidGunTargets", "KsRaidMeleeTargets" })
        {
            var query = SProtoMan.Index<UtilityQueryPrototype>(queryId);
            var light = query.Considerations.OfType<TargetVisibleInLightCon>().SingleOrDefault();
            Assert.That(light, Is.Not.Null, $"{queryId} does not ask for light");
            Assert.That(light!.ProximityRange, Is.EqualTo(0f), $"{queryId}: an unlit target in reach is not picked");
        }

        foreach (var queryId in new[] { "NearbyGunTargets", "NearbyMeleeTargets", "KsTurretGunTargets" })
        {
            Assert.That(SProtoMan.Index<UtilityQueryPrototype>(queryId).Considerations.OfType<TargetVisibleInLightCon>(), Is.Empty,
                $"{queryId} must not ask for light: every turret and mob reads it");
        }

        // The base scavenger's own root, and every compound the raid's fight names, exist (a typo is not caught until planned).
        foreach (var compound in new[] { "KsRaidFootsoldierCompound", "KsRaidRangedCombatCompound", "KsRaidGunCombatCompound", "KsRaidMeleeCombatCompound", "KsRaidMeleeAttackTargetCompound" })
        {
            Assert.That(SProtoMan.HasIndex<HTNCompoundPrototype>(compound), Is.True, compound);
        }

        var unchanged = SProtoMan.Index(_stockFootsoldier);
        Assert.That(unchanged.TryGetComponent<HTNComponent>(out var stockHtn, Factory), Is.True);
        Assert.That(stockHtn!.RootTask.Task.Id, Is.EqualTo("SimpleHumanoidHostileCompound"), "the stock footsoldier is left alone");
    }
}
