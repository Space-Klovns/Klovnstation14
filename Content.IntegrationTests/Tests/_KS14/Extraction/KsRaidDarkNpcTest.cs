#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.HTN.PrimitiveTasks.Operators;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.NPC;
using Content.Shared.Light.Components;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Content: the raid's NPCs, set up for a raid with no ambient light, do not go after a hostile they could not aim at.
///         Every NPC the module's raids place is spawned, each on a map of its own, beside a hostile: brightly lit, dimly
///         lit (in light a stock operative sees by, but too dim to aim at), and, for the scavengers, unlit close up and
///         unlit at range. The NanoTrasen paramilitary are asked what their perception sees; the scavengers, which see
///         through their target queries, what every query their plans use picks: as an operative's, theirs ignore the
///         light close up (within the perception default's proximity range) and not beyond it. Controls: the lit hostile
///         is found, and the stock NPC each raid kind is made from does find the dim one (or the unlit one at range). The module's data is
///         not static, so the YAML linter does not demand it of public checkouts; without the module the test is
///         ignored.
/// </summary>
[TestFixture]
public sealed class KsRaidDarkNpcTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, ServerLightTree = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsRaidDarkNpcTestLamp
  components:
  - type: PointLight
    radius: 4
    energy: 5

- type: entity
  id: KsRaidDarkNpcTestDimLamp
  components:
  - type: PointLight
    radius: 14
    energy: 1
";

    // Test-only ids: instance fields, as the YAML linter checks only static ones.
    private readonly EntProtoId _lamp = "KsRaidDarkNpcTestLamp";
    private readonly EntProtoId _dimLamp = "KsRaidDarkNpcTestDimLamp";

    // The module's.
    private readonly EntProtoId _moduleRule = "KsExtractionRule";
    private readonly ProtoId<NpcFactionPrototype> _contractor = "KsContractor";
    private readonly ProtoId<NpcFactionPrototype> _nanoTrasenOperative = "KsNanoTrasenOperative";

    // Upstream's: the hostile, and the stock mob the scavengers are made from.
    private static readonly EntProtoId TargetPrototype = "MobHuman";
    private static readonly EntProtoId StockFootsoldierPrototype = "MobSyndicateFootsoldier";
    private static readonly ProtoId<NpcFactionPrototype> SyndicateFaction = "Syndicate";

    /// <summary>
    ///     How far the hostile stands at range: past any NPC's proximity range, inside its sight.
    /// </summary>
    private const float RangeTiles = 6f;

    /// <summary>
    ///     How far an unlit hostile stands to be inside an NPC's proximity range: half of the perception component's default.
    /// </summary>
    private static readonly float CloseTiles = new NpcPerceptionComponent().ProximityRange / 2f;

    private enum Lighting : byte
    {
        Lit,
        Dim,
        Dark,
        Ambient, // the raid's roof light, no lamp
        AmbientLit, // the same, and a lamp
    }

    private Color _ambient;

    [Test]
    public async Task RaidNpcsLeaveAHostileTheyCouldNotAimAtAlone()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore("The raid's NPCs are module data and the module is not here.");
            return;
        }

        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);

        var raidNpcs = GetRaidNpcs(out _);
        Assert.That(raidNpcs, Is.Not.Empty, "the module's raids place no NPC");

        var dimOffset = await FindDimOffset();
        var checkedNanoTrasen = 0;
        var checkedScavengers = 0;

        foreach (var npc in raidNpcs)
        {
            var (probeUid, _) = await SpawnScene(npc, Lighting.Lit, RangeTiles, 0f);
            var factionSystem = SEntMan.System<NpcFactionSystem>();

            if (factionSystem.IsMember(probeUid, _nanoTrasenOperative))
            {
                checkedNanoTrasen++;
                Assert.That(await PerceptionSees(npc, Lighting.Lit, RangeTiles, dimOffset), Is.True, $"{npc.Id}: a lit hostile at range should be seen");
                Assert.That(await PerceptionSees(npc, Lighting.Dim, RangeTiles, dimOffset), Is.False,
                    $"{npc.Id}: a hostile too dimly lit to aim at should not be seen from afar");

                // Control: the dim spot is one the stock operative this one is made from does see.
                var stock = StockOf(npc, raidNpcs);
                Assert.That(await PerceptionSees(stock, Lighting.Dim, RangeTiles, dimOffset), Is.True,
                    $"control: the stock {stock.Id} should see the dimly lit hostile, or the dim spot proves nothing");
            }
            else if (factionSystem.IsMember(probeUid, SyndicateFaction))
            {
                checkedScavengers++;
                Assert.That(await QueriesPick(npc, Lighting.Lit, RangeTiles, dimOffset), Is.True, $"{npc.Id}: a lit hostile at range should be picked");
                Assert.That(await QueriesPick(npc, Lighting.Dim, RangeTiles, dimOffset), Is.False,
                    $"{npc.Id}: a hostile too dimly lit to aim at should not be picked");
                Assert.That(CloseTiles, Is.LessThan(RangeTiles), "setup: the close hostile is closer than the one at range");
                Assert.That(new NpcPerceptionComponent().ProximityRange, Is.LessThan(RangeTiles), "setup: the far one is beyond the proximity range");
                Assert.That(await QueriesPick(npc, Lighting.Dark, RangeTiles, dimOffset), Is.False,
                    $"{npc.Id}: an unlit hostile beyond the proximity range should not be picked");
                Assert.That(await QueriesPick(npc, Lighting.Dark, CloseTiles, dimOffset), Is.True,
                    $"{npc.Id}: an unlit hostile inside the proximity range should be picked, as an operative sees one");

                // Control: the stock footsoldier, whose queries ask for no light, picks the unlit one at range.
                Assert.That(await QueriesPick(StockFootsoldierPrototype, Lighting.Dark, RangeTiles, dimOffset), Is.True,
                    "control: the stock footsoldier should pick an unlit hostile at range, or the scene proves nothing");
            }
            else
            {
                Assert.Fail($"{npc.Id} is neither NanoTrasen paramilitary nor a Syndicate scavenger: this test does not know what it should see");
            }
        }

        Assert.That(checkedNanoTrasen, Is.GreaterThan(0), "the module's raids place no NanoTrasen paramilitary");
        Assert.That(checkedScavengers, Is.GreaterThan(0), "the module's raids place no scavengers");
    }

    /// <summary>
    ///     Every NPC the module's raids place, found through the rule's themes, and, as <paramref name="brightestRoofLight"/>, the brightest <see cref="KsRaidThemePrototype.RoofLight"/> of their themes.
    /// </summary>
    private List<EntProtoId> GetRaidNpcs(out Color brightestRoofLight)
    {
        Assert.That(SProtoMan.Index(_moduleRule).TryGetComponent<KsExtractionRuleComponent>(out var moduleRule, SEntMan.ComponentFactory), Is.True);
        var raidNpcs = new List<EntProtoId>();
        brightestRoofLight = Color.Black;
        foreach (var raid in moduleRule!.Raids)
        {
            foreach (var themeId in raid.Themes)
            {
                var theme = SProtoMan.Index(themeId);
                if (theme.RoofLight.R > brightestRoofLight.R)
                    brightestRoofLight = theme.RoofLight;

                foreach (var entry in theme.Zones.SelectMany(zone => zone.Npcs))
                {
                    if (!raidNpcs.Contains(entry.Entity))
                        raidNpcs.Add(entry.Entity);
                }
            }
        }

        return raidNpcs;
    }

    /// <summary>
    ///     The raid's ambient light, what the roof over its grid leaves inside before any lamp, is 10% grey at 150 to 175
    ///         alpha (as the owner asked),
    ///         and no raid NPC without night vision sees a hostile it alone lights, though one under a lamp is seen.
    /// </summary>
    [Test]
    public async Task RaidNpcsDoNotSeeAHostileInTheRaidsAmbientLightAlone()
    {
        if (!SProtoMan.HasIndex(_moduleRule))
        {
            Assert.Ignore("The raid's NPCs are module data and the module is not here.");
            return;
        }

        await OverrideCVar(Side.Server, KsCCVars.NpcLightDetection, true);

        var raidNpcs = GetRaidNpcs(out _ambient);
        Assert.That(_ambient.R, Is.EqualTo(0.10f).Within(0.005f), "the raid's roof light is 10% grey");
        Assert.That(_ambient.A, Is.InRange(150f / 255f, 175f / 255f), "the raid's roof light is drawn at 150 to 175 alpha");
        Assert.That(raidNpcs, Is.Not.Empty, "the module's raids place no NPC");

        var checkedNanoTrasen = 0;
        var checkedScavengers = 0;
        foreach (var npc in raidNpcs)
        {
            var (probeUid, _) = await SpawnScene(npc, Lighting.Lit, RangeTiles, 0f);
            var factionSystem = SEntMan.System<NpcFactionSystem>();

            if (factionSystem.IsMember(probeUid, _nanoTrasenOperative))
            {
                checkedNanoTrasen++;
                Assert.That(await PerceptionSees(npc, Lighting.AmbientLit, RangeTiles, 0f), Is.True,
                    $"{npc.Id}: a hostile under a lamp in the ambient light should be seen");
                Assert.That(await PerceptionSees(npc, Lighting.Ambient, RangeTiles, 0f), Is.False,
                    $"{npc.Id}: a hostile lit by the ambient light alone should not be seen from afar");
            }
            else if (factionSystem.IsMember(probeUid, SyndicateFaction))
            {
                checkedScavengers++;
                Assert.That(await QueriesPick(npc, Lighting.AmbientLit, RangeTiles, 0f), Is.True,
                    $"{npc.Id}: a hostile under a lamp in the ambient light should be picked");
                Assert.That(await QueriesPick(npc, Lighting.Ambient, RangeTiles, 0f), Is.False,
                    $"{npc.Id}: a hostile lit by the ambient light alone should not be picked from afar");
            }
            else
            {
                Assert.Fail($"{npc.Id} is neither NanoTrasen paramilitary nor a Syndicate scavenger: this test does not know what it should see");
            }
        }

        Assert.That(checkedNanoTrasen, Is.GreaterThan(0), "the module's raids place no NanoTrasen paramilitary");
        Assert.That(checkedScavengers, Is.GreaterThan(0), "the module's raids place no scavengers");
    }

    /// <summary>
    ///     The stock NPC a raid NPC is made from: its prototype's first parent, followed past any parent that is itself a
    ///         raid NPC (a variant of another raid spawner has the raid's darkness settings too).
    /// </summary>
    private EntProtoId StockOf(EntProtoId npc, List<EntProtoId> raidNpcs)
    {
        var current = npc;
        do
        {
            var parents = SProtoMan.Index(current).Parents;
            Assert.That(parents, Is.Not.Null.And.Not.Empty, $"{current.Id} has no stock parent");
            current = parents![0];
        }
        while (raidNpcs.Contains(current));

        return current;
    }

    /// <summary>
    ///     How far from the dim lamp the light is clear of zero and of the raid NPCs' aim level: a probe on a map of its
    ///         own, each probe new so none has a cached level.
    /// </summary>
    private async Task<float> FindDimOffset()
    {
        var aimLevel = new NpcPerceptionComponent().DarkAimLightLevel;
        var map = await Pair.CreateTestMap();
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var lightSystem = SEntMan.System<NpcLightDetectionSystem>();
        EntityUid gridUid = default;
        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-2, -2), new Vector2i(20, 2)).Owner;
            SEntMan.SpawnEntity(_dimLamp, new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)));
        });
        await Pair.RunTicksSync(10);

        float? found = null;
        var levels = new List<string>();
        await Server.WaitPost(() =>
        {
            for (var x = 1f; x <= 16f && found == null; x += 0.25f)
            {
                var probeUid = SEntMan.SpawnEntity(TargetPrototype, new EntityCoordinates(gridUid, new Vector2(0.5f + x, 0.5f)));
                var level = lightSystem.GetLightLevel(probeUid);
                SEntMan.DeleteEntity(probeUid);
                levels.Add($"{x}:{level:0.000}");
                // Below 70% of the stock aim level: the raid NPCs see from 80% of it (0.08), just above the raid's own light.
                if (level >= aimLevel * 0.4f && level <= aimLevel * 0.7f)
                    found = x;
            }
        });

        Assert.That(found, Is.Not.Null, $"no spot in dim light along the lamp's reach: {string.Join(" ", levels)}");
        return found!.Value;
    }

    /// <summary>
    ///     A map of its own with the NPC at the origin, asleep so nothing moves, and a hostile <paramref name="distance"/>
    ///         tiles away, lit as asked. Returns the NPC (what a spawner made, for a spawner) and the hostile.
    /// </summary>
    private async Task<(EntityUid NpcUid, EntityUid TargetUid)> SpawnScene(EntProtoId npc, Lighting lighting, float distance, float dimOffset)
    {
        var map = await Pair.CreateTestMap();
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        EntityUid gridUid = default, targetUid = default;
        await Server.WaitPost(() =>
        {
            gridUid = MakeGrid(SEntMan, tileDefinitionManager, map.MapId, map.Grid, new Vector2i(-4, -4), new Vector2i(30, 4)).Owner;
            SEntMan.SpawnEntity(npc, new EntityCoordinates(gridUid, new Vector2(0.5f, 0.5f)));

            var targetPosition = new Vector2(0.5f + distance, 0.5f);
            targetUid = SEntMan.SpawnEntity(TargetPrototype, new EntityCoordinates(gridUid, targetPosition));
            var factionSystem = SEntMan.System<NpcFactionSystem>();
            factionSystem.ClearFactions(targetUid);
            factionSystem.AddFaction(targetUid, _contractor);

            if (lighting is Lighting.Ambient or Lighting.AmbientLit)
            {
                SEntMan.EnsureComponent<MapLightComponent>(map.MapUid);
                SEntMan.EnsureComponent<ImplicitRoofComponent>(gridUid).Color = _ambient;
            }

            switch (lighting)
            {
                case Lighting.AmbientLit:
                case Lighting.Lit:
                    SEntMan.SpawnEntity(_lamp, new EntityCoordinates(gridUid, targetPosition));
                    break;
                case Lighting.Dim:
                    SEntMan.SpawnEntity(_dimLamp, new EntityCoordinates(gridUid, targetPosition + new Vector2(dimOffset, 0f)));
                    break;
            }
        });

        // A spawner makes its mob on the next tick.
        await Pair.RunTicksSync(10);

        EntityUid npcUid = default;
        await Server.WaitPost(() =>
        {
            var query = SEntMan.AllEntityQueryEnumerator<HTNComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.MapUid == map.MapUid)
                    npcUid = uid;
            }

            Assert.That(npcUid, Is.Not.EqualTo(default(EntityUid)), $"{npc.Id} made no NPC");
            SEntMan.System<NPCSystem>().SleepNPC(npcUid);
        });

        return (npcUid, targetUid);
    }

    private async Task<bool> PerceptionSees(EntProtoId npc, Lighting lighting, float distance, float dimOffset)
    {
        var (npcUid, targetUid) = await SpawnScene(npc, lighting, distance, dimOffset);
        var sees = false;
        await Server.WaitPost(() =>
        {
            var perceptionSystem = SEntMan.System<NpcPerceptionSystem>();
            Assert.That(SEntMan.HasComponent<NpcPerceptionComponent>(npcUid), Is.True, $"{npc.Id} has no perception to ask");
            perceptionSystem.UpdateNow(npcUid);
            sees = perceptionSystem.TryGetContact(npcUid, targetUid, out var contact) && contact.State == NpcContactState.Visible;
        });

        return sees;
    }

    /// <summary>
    ///     Whether any utility query the NPC's plans use, from its root task down, picks the hostile.
    /// </summary>
    private async Task<bool> QueriesPick(EntProtoId npc, Lighting lighting, float distance, float dimOffset)
    {
        var (npcUid, targetUid) = await SpawnScene(npc, lighting, distance, dimOffset);
        var picked = false;
        await Server.WaitPost(() =>
        {
            var htnComponent = SEntMan.GetComponent<HTNComponent>(npcUid);
            var queries = new HashSet<ProtoId<UtilityQueryPrototype>>();
            CollectQueries(htnComponent.RootTask.Task, queries, new HashSet<ProtoId<HTNCompoundPrototype>>());
            Assert.That(queries, Is.Not.Empty, $"{npc.Id} plans with no utility query");

            var utilitySystem = SEntMan.System<NPCUtilitySystem>();
            foreach (var query in queries)
            {
                var blackboard = new NPCBlackboard();
                blackboard.SetValue(NPCBlackboard.Owner, npcUid);
                if (utilitySystem.GetEntities(blackboard, query, bestOnly: false).Entities.TryGetValue(targetUid, out var score) && score > 0f)
                    picked = true;
            }
        });

        return picked;
    }

    private void CollectQueries(
        ProtoId<HTNCompoundPrototype> compoundId,
        HashSet<ProtoId<UtilityQueryPrototype>> queries,
        HashSet<ProtoId<HTNCompoundPrototype>> visited)
    {
        if (!visited.Add(compoundId))
            return;

        foreach (var branch in SProtoMan.Index(compoundId).Branches)
        {
            foreach (var task in branch.Tasks)
            {
                switch (task)
                {
                    case HTNCompoundTask compoundTask:
                        CollectQueries(compoundTask.Task, queries, visited);
                        break;
                    case HTNPrimitiveTask primitiveTask:
                        if (primitiveTask.Operator is UtilityOperator utilityOperator)
                            queries.Add(utilityOperator.Prototype);

                        foreach (var service in primitiveTask.Services)
                        {
                            queries.Add(service.Prototype);
                        }

                        break;
                }
            }
        }
    }
}
