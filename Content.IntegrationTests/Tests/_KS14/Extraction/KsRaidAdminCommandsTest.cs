#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Administration.Managers;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using NUnit.Framework;
using Robust.Client.Console;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The extraction raid admin commands, run as an admin runs them, through the console host with a session: what
///         each does to the round, what it prints back, and that each refuses, in words, when there is nothing to act
///         on. Mechanism tests: the rules and themes are the shared test ones.
/// </summary>
[TestFixture]
public sealed class KsRaidAdminCommandsTest : GameTest
{
    private readonly EntProtoId _longRule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _poweredRule = KsRaidTestPrototypes.Ids.PoweredRuleId;
    private readonly EntProtoId _populatedRule = KsRaidTestPrototypes.Ids.PopulatedRuleId;
    private readonly ProtoId<KsRaidThemePrototype> _otherTheme = KsRaidTestPrototypes.Ids.ZonedThemeId;
    private readonly ProtoId<KsRaidThemePrototype> _longRuleTheme = KsRaidTestPrototypes.Ids.ThemeId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _responseRule = KsRaidTestPrototypes.Ids.ResponseRuleId;

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;
    private const int TimeSlackSeconds = 3;

    // Any seed will do, as the test only needs the same one twice.
    private const int SomeSeed = 12345;

    /// <summary>
    ///     How far from the wanted tile the command may put someone, to find a free one.
    /// </summary>
    private const int TeleportSlackTiles = 3;

    private readonly List<(string Text, bool Error)> _lines = new();
    private EventHandler<AddStringArgs>? _lineHandler;

    [SetUp]
    public async Task StartCapturingOutput()
    {
        _lineHandler = (_, args) =>
        {
            if (!args.Local)
                _lines.Add((args.Text.ToString(), args.Error));
        };

        await Client.WaitPost(() => Client.ResolveDependency<IClientConsoleHost>().AddString += _lineHandler);
    }

    [TearDown]
    public async Task StopCapturingOutput()
    {
        if (_lineHandler != null)
            await Client.WaitPost(() => Client.ResolveDependency<IClientConsoleHost>().AddString -= _lineHandler);
    }

    private async Task MakeCallerAdmin()
    {
        await Server.WaitPost(() =>
        {
            var adminManager = Server.ResolveDependency<IAdminManager>();
            var session = Pair.Player!;
            adminManager.PromoteHost(session);
            if (!adminManager.IsAdmin(session))
                adminManager.ReAdmin(session);
        });
    }

    /// <summary>
    ///     Runs the command as the admin caller and returns what it printed back.
    /// </summary>
    private async Task<List<(string Text, bool Error)>> Run(string command)
    {
        _lines.Clear();
        await Server.WaitPost(() => Server.ResolveDependency<IConsoleHost>().ExecuteCommand(Pair.Player!, command));
        await Pair.RunTicksSync(SettleTicks);
        return new List<(string Text, bool Error)>(_lines);
    }

    /// <summary>
    ///     Runs the registered command on a shell of our own, as the caller: the test console host fails any test whose
    ///         command writes an error, so a refusal can only be read this way.
    /// </summary>
    private async Task<List<(string Text, bool Error)>> RunDirect(string command)
    {
        var shell = new RecordingShell(Server.ResolveDependency<IConsoleHost>(), Pair.Player);
        var parts = command.Split(' ');
        await Server.WaitPost(() => shell.ConsoleHost.AvailableCommands[parts[0]].Execute(shell, command, parts[1..]));
        return shell.Lines;
    }

    private sealed class RecordingShell(IConsoleHost host, ICommonSession? player) : IConsoleShell
    {
        public readonly List<(string Text, bool Error)> Lines = new();

        public IConsoleHost ConsoleHost => host;
        public bool IsLocal => false;
        public bool IsServer => true;
        public ICommonSession? Player => player;

        public void ExecuteCommand(string command) => host.ExecuteCommand(player, command);
        public void RemoteExecuteCommand(string command) => host.RemoteExecuteCommand(player, command);
        public void WriteLine(string text) => Lines.Add((text, false));
        public void WriteLine(FormattedMessage message) => Lines.Add((message.ToString(), false));
        public void WriteError(string text) => Lines.Add((text, true));
        public void Clear() => Lines.Clear();
    }

    private string Localize(string id, params (string, object)[] args)
    {
        return Server.ResolveDependency<ILocalizationManager>().GetString(id, args);
    }

    private async Task<EntityUid> WaitForRaid(EntityUid ruleUid)
    {
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        await Pair.RunTicksSync(SettleTicks);
        return raidMapUid;
    }

    private static void AssertRefusedWith(List<(string Text, bool Error)> lines, string expected)
    {
        Assert.That(lines.Where(line => line.Error).Select(line => line.Text), Does.Contain(expected), "the command should have refused with its message");
    }

    [Test]
    public async Task EveryCommandRefusesWithoutARunningRound()
    {
        await MakeCallerAdmin();
        var noRule = Localize("ks-raid-admin-no-rule");

        foreach (var command in new[] { "ks_raid_regenerate", "ks_raid_time 10", "ks_raid_power off", "ks_raid_state", "ks_raid_tp insertion", "ks_raid_response" })
        {
            AssertRefusedWith(await RunDirect(command), noRule);
        }
    }

    [Test]
    public async Task EveryCommandHasHelpAndCompletionInTheCallersLanguage()
    {
        var host = Server.ResolveDependency<IConsoleHost>();
        var commands = new[] { "ks_raid_regenerate", "ks_raid_time", "ks_raid_power", "ks_raid_state", "ks_raid_tp", "ks_raid_response" };

        await Server.WaitAssertion(() =>
        {
            foreach (var name in commands)
            {
                Assert.That(host.AvailableCommands.TryGetValue(name, out var command), Is.True, $"{name} should be registered");
                Assert.That(command!.Description, Is.Not.Empty.And.Not.StartWith("ks-raid-"), $"{name} should have a description");
                Assert.That(command.Help, Is.Not.Empty.And.Not.StartWith("ks-raid-"), $"{name} should have help text");
                Assert.That(command.Help, Does.Contain(name), $"{name}'s help should show how to type it");
            }

            var shell = new ConsoleShell(host, null, true);
            var themeHints = host.AvailableCommands["ks_raid_regenerate"].GetCompletion(shell, new[] { "" });
            Assert.That(themeHints.Options.Select(option => option.Value), Does.Contain(_otherTheme.Id), "the theme argument should complete to theme ids");
            Assert.That(host.AvailableCommands["ks_raid_tp"].GetCompletion(shell, new[] { "" }).Options, Is.Not.Empty, "the teleport target should complete");
            Assert.That(host.AvailableCommands["ks_raid_power"].GetCompletion(shell, new[] { "" }).Options, Is.Not.Empty, "the power argument should complete");
        });
    }

    [Test]
    public async Task RegenerateOpensAFreshRaidOnTheLastRaidWithTheGivenThemeAndSeed()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        var firstMapUid = await WaitForRaid(ruleUid);

        Assert.That(SComp<KsExtractionRuleComponent>(ruleUid).Raids, Has.Count.EqualTo(1), "precondition: the only raid is the last");

        // A theme of the rule's own.
        var lines = await Run("ks_raid_regenerate - " + SomeSeed);
        Assert.That(lines.Where(line => line.Error), Is.Empty, "the command should not refuse");
        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(firstMapUid) || SEntMan.IsQueuedForDeletion(firstMapUid), Is.True, "the old raid map should be purged at once"));

        var secondMapUid = await WaitForRaid(ruleUid);
        List<Vector2i> firstInsertions = new();
        int firstRooms = 0;
        await Server.WaitAssertion(() =>
        {
            var rule = SComp<KsExtractionRuleComponent>(ruleUid);
            var raidMap = SComp<KsRaidMapComponent>(secondMapUid);
            Assert.That(secondMapUid, Is.Not.EqualTo(firstMapUid), "a new raid map should have been made");
            Assert.That(rule.RaidIndex, Is.EqualTo(0), "the round should still be on its only raid");
            Assert.That(rule.RaidsCompleted, Is.EqualTo(0), "a purge by an admin is not a completed raid");
            Assert.That(rule.Phase, Is.EqualTo(KsRaidPhase.Active), "the round should go on");
            Assert.That(raidMap.Seed - (raidMap.Attempts - 1), Is.EqualTo(SomeSeed), "the map should come from the seed given");
            firstInsertions = new List<Vector2i>(raidMap.InsertionTiles);
            firstRooms = raidMap.Rooms.Count;
        });

        // A theme named, and the same seed again with the same theme: the same map.
        for (var time = 0; time < 2; time++)
        {
            lines = await Run($"ks_raid_regenerate {_otherTheme.Id} {SomeSeed}");
            Assert.That(lines.Where(line => line.Error), Is.Empty, "the command should not refuse");
            var mapUid = await WaitForRaid(ruleUid);

            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(mapUid);
                Assert.That(raidMap.Theme, Is.EqualTo(_otherTheme), "the theme given should be the one used");
                Assert.That(raidMap.Seed - (raidMap.Attempts - 1), Is.EqualTo(SomeSeed));

                if (time == 0)
                {
                    firstInsertions = new List<Vector2i>(raidMap.InsertionTiles);
                    firstRooms = raidMap.Rooms.Count;
                    return;
                }

                Assert.That(raidMap.Rooms, Has.Count.EqualTo(firstRooms), "the same theme and seed should make the same map");
                Assert.That(raidMap.InsertionTiles, Is.EqualTo(firstInsertions), "the same theme and seed should make the same map");
            });
        }

        // No arguments: back to the rule's own theme.
        await Run("ks_raid_regenerate");
        var lastMapUid = await WaitForRaid(ruleUid);
        await Server.WaitAssertion(() => Assert.That(SComp<KsRaidMapComponent>(lastMapUid).Theme, Is.EqualTo(_longRuleTheme), "with no theme given, the raid's own is used"));
    }

    [Test]
    public async Task RegenerateWhileTheRaidIsBeingMadeStartsOverFromTheGivenSeed()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Generating, GenerationCapSeconds);

        var lines = await Run("ks_raid_regenerate - " + SomeSeed);
        Assert.That(lines.Where(line => line.Error), Is.Empty, "the command should not refuse");

        var mapUid = await WaitForRaid(ruleUid);
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(mapUid);
            Assert.That(raidMap.Seed - (raidMap.Attempts - 1), Is.EqualTo(SomeSeed), "the raid should be the one made from the new seed");
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsRaidGenerationSystem>().RunningJobs, Is.EqualTo(0), "the old generation should have been stopped");
            Assert.That(SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid, Is.EqualTo(mapUid));
        });
    }

    [Test]
    public async Task RegenerateRefusesBadArguments()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        var mapUid = await WaitForRaid(ruleUid);

        AssertRefusedWith(await RunDirect("ks_raid_regenerate NoSuchRaidTheme"), Localize("ks-raid-regenerate-command-bad-theme", ("theme", "NoSuchRaidTheme")));
        AssertRefusedWith(await RunDirect("ks_raid_regenerate - notanumber"), Localize("ks-raid-regenerate-command-bad-seed", ("seed", "notanumber")));

        await Server.WaitAssertion(() => Assert.That(SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid, Is.EqualTo(mapUid), "a refused command should leave the raid alone"));
    }

    [Test]
    public async Task TimeSetsTheTimeRemaining()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        await WaitForRaid(ruleUid);
        var ruleSystem = Server.System<KsExtractionRuleSystem>();

        const float asked = 120f;
        var lines = await Run($"ks_raid_time {asked}");
        Assert.That(lines.Where(line => line.Error), Is.Empty, "the command should not refuse");

        // A few ticks of the settle have passed since: well under a second.
        await Server.WaitAssertion(() =>
        {
            var remaining = ruleSystem.GetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)));
            Assert.That(remaining, Is.Not.Null);
            Assert.That(remaining!.Value.TotalSeconds, Is.EqualTo(asked).Within(2f), "the raid should have the time asked for left");
        });

        AssertRefusedWith(await RunDirect("ks_raid_time -5"), Localize("ks-raid-time-command-bad-seconds", ("seconds", "-5")));
        AssertRefusedWith(await RunDirect("ks_raid_time soon"), Localize("ks-raid-time-command-bad-seconds", ("seconds", "soon")));
        await Server.WaitAssertion(() =>
        {
            var remaining = ruleSystem.GetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)));
            Assert.That(remaining!.Value.TotalSeconds, Is.GreaterThan(asked - 5f), "a refused command should leave the clock alone");
        });

        // Zero ends it: the purge begins.
        await Run("ks_raid_time 0");
        Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Collapsing), "no time left should begin the purge");

        // And the clock can't be set once it has.
        AssertRefusedWith(await RunDirect("ks_raid_time 100"), Localize("ks-raid-time-command-not-active"));
    }

    [Test]
    public async Task PowerSwitchesTheFacilityAndStateReportsIt()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _poweredRule);
        var raidMapUid = await WaitForRaid(ruleUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();

        foreach (var on in new[] { false, true })
        {
            var lines = await Run(on ? "ks_raid_power on" : "ks_raid_power off");
            Assert.That(lines.Where(line => line.Error), Is.Empty, "the command should not refuse");
            await Server.WaitAssertion(() => Assert.That(powerSystem.IsPowered(raidMapUid), Is.EqualTo(on), "the facility's power should follow the command"));

            lines = await Run("ks_raid_state");
            Assert.That(lines.Select(line => line.Text), Does.Contain(Localize("ks-raid-state-command-power", ("power", on ? "on" : "off"))), "the state should report the power");
        }

        AssertRefusedWith(await RunDirect("ks_raid_power maybe"), Localize("shell-wrong-arguments-number"));
    }

    [Test]
    public async Task ResponseSendsTheResponseForceOnceARaid()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _responseRule);
        var raidMapUid = await WaitForRaid(ruleUid);

        var lines = await Run("ks_raid_response");
        Assert.That(lines.Where(line => line.Error), Is.Empty, "the command should not refuse");
        Assert.That(lines.Select(line => line.Text), Does.Contain(Localize("ks-raid-response-command-done")));
        await Server.WaitAssertion(() =>
        {
            var state = SComp<KsRaidResponseStateComponent>(raidMapUid);
            Assert.That(state.Phase, Is.EqualTo(KsRaidResponsePhase.Triggered), "the response should be on its way");
            Assert.That(state.TriggerIndex, Is.EqualTo(-1), "an admin, not a trigger, should have sent it");
        });

        AssertRefusedWith(await RunDirect("ks_raid_response"), Localize("ks-raid-response-command-refused"));
        AssertRefusedWith(await RunDirect("ks_raid_response now"), Localize("shell-wrong-arguments-number"));
    }

    [Test]
    public async Task ResponseRefusesOnARaidWithoutOne()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        await WaitForRaid(ruleUid);

        AssertRefusedWith(await RunDirect("ks_raid_response"), Localize("ks-raid-response-command-refused"));
    }

    [Test]
    public async Task PowerRefusesOnARaidWithoutAPlant()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        await WaitForRaid(ruleUid);

        AssertRefusedWith(await RunDirect("ks_raid_power off"), Localize("ks-raid-power-command-no-plant"));
    }

    [Test]
    public async Task StatePrintsTheRaid()
    {
        await MakeCallerAdmin();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _populatedRule);
        var raidMapUid = await WaitForRaid(ruleUid);

        var lines = (await Run("ks_raid_state")).Select(line => line.Text).ToList();

        // What the raid is, read from it, to compare with what was printed.
        await Server.WaitAssertion(() =>
        {
            var rule = SComp<KsExtractionRuleComponent>(ruleUid);
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var theme = SProtoMan.Index(raidMap.Theme);

            Assert.That(lines, Does.Contain(Localize("ks-raid-state-command-phase", ("raid", rule.RaidIndex + 1), ("total", rule.Raids.Count), ("phase", "active"))));
            Assert.That(lines, Has.Some.Contain(raidMap.Theme.Id).And.Contain(raidMap.Seed.ToString(System.Globalization.CultureInfo.InvariantCulture)), "the theme and seed should be printed");

            // The clock has run a little between the command and here.
            var remainingSeconds = (int) Server.System<KsExtractionRuleSystem>().GetTimeRemaining((ruleUid, rule))!.Value.TotalSeconds;
            var timeLines = Enumerable.Range(remainingSeconds - TimeSlackSeconds, TimeSlackSeconds * 2 + 2).Select(seconds => Localize("ks-raid-state-command-time", ("seconds", seconds)));
            Assert.That(lines.Intersect(timeLines), Is.Not.Empty, "the time left should be printed");

            for (var zone = 0; zone < theme.Zones.Count; zone++)
            {
                var rooms = raidMap.Rooms.Count(room => room.Zone == zone);
                Assert.That(lines, Does.Contain(Localize("ks-raid-state-command-zone", ("zone", zone), ("rooms", rooms))), $"zone {zone}'s rooms should be counted");
            }

            var kinds = new Dictionary<string, int>();
            var query = SEntMan.AllEntityQueryEnumerator<HTNComponent, TransformComponent, MetaDataComponent>();
            while (query.MoveNext(out _, out _, out var transformComponent, out var metaDataComponent))
            {
                if (transformComponent.MapUid == raidMapUid && metaDataComponent.EntityPrototype is { } prototype)
                    kinds[prototype.ID] = kinds.GetValueOrDefault(prototype.ID) + 1;
            }

            Assert.That(kinds, Is.Not.Empty, "precondition: the raid has NPCs");
            Assert.That(lines, Does.Contain(Localize("ks-raid-state-command-npcs", ("count", kinds.Values.Sum()))));
            foreach (var (kind, count) in kinds)
            {
                Assert.That(lines, Does.Contain(Localize("ks-raid-state-command-npc-kind", ("kind", kind), ("count", count))), $"{kind} should be counted");
            }

            Assert.That(lines, Does.Contain(Localize("ks-raid-state-command-power", ("power", "none"))), "a raid with no plant should say so");
        });
    }

    [Test]
    public async Task TeleportMovesTheCallersBodyToEachPlace()
    {
        await MakeCallerAdmin();
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _poweredRule);
        var raidMapUid = await WaitForRaid(ruleUid);

        KsRaidMapComponent raidMap = default!;
        var plantTile = Vector2i.Zero;
        await Server.WaitPost(() =>
        {
            raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            plantTile = SComp<KsRaidPowerComponent>(raidMapUid).PlantTiles[0];
        });

        Assert.That(raidMap.Connectors, Is.Not.Empty, "precondition: the cored raid has connectors");
        Assert.That(raidMap.InsertionTiles, Has.Count.GreaterThan(1), "precondition: the raid has several insertions");
        Assert.That(raidMap.ExtractionTiles, Is.Not.Empty, "precondition: the raid has an extraction tile");

        var cases = new List<(string Command, Func<Vector2i, bool> Near)>
        {
            ("ks_raid_tp insertion", tile => IsNear(tile, raidMap.InsertionTiles[0])),
            ("ks_raid_tp insertion 1", tile => IsNear(tile, raidMap.InsertionTiles[1])),
            ("ks_raid_tp connector", tile => IsInside(tile, raidMap.Rooms[raidMap.Connectors[0].Room].Bounds)),
            ("ks_raid_tp plant", tile => IsNear(tile, plantTile)),
            ("ks_raid_tp beacon", tile => IsNear(tile, raidMap.ExtractionTiles[0])),
        };

        foreach (var (command, near) in cases)
        {
            await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(mobUid, testMap.GridCoords));
            Assert.That(MapOf(mobUid), Is.Not.EqualTo(raidMapUid), "precondition: the caller starts away from the raid");

            var lines = await Run(command);
            Assert.That(lines.Where(line => line.Error), Is.Empty, $"{command} should not refuse");

            await Server.WaitAssertion(() =>
            {
                Assert.That(MapOf(mobUid), Is.EqualTo(raidMapUid), $"{command} should put the body in the raid");
                var tile = Server.System<SharedMapSystem>().TileIndicesFor(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), SComp<TransformComponent>(mobUid).Coordinates);
                Assert.That(near(tile), Is.True, $"{command} put the body at {tile}, away from where it was meant to");
            });
        }

        // A place the map has none of leaves the body where it is.
        await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(mobUid, testMap.GridCoords));
        AssertRefusedWith(await RunDirect("ks_raid_tp insertion 999"), Localize("ks-raid-tp-command-no-destination", ("target", "insertion"), ("index", 999)));
        Assert.That(MapOf(mobUid), Is.Not.EqualTo(raidMapUid), "a refused teleport should not move the body");
    }

    [Test]
    public async Task TeleportRefusesWithoutABodyOrARaid()
    {
        await MakeCallerAdmin();
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, null));

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _longRule);
        await WaitForRaid(ruleUid);

        AssertRefusedWith(await RunDirect("ks_raid_tp insertion"), Localize("ks-raid-tp-command-no-body"));

        // With a body but between raids.
        EntityUid mobUid = default;
        await Server.WaitPost(() =>
        {
            mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid);
        });

        await Run("ks_raid_time 0");
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Finished, GenerationCapSeconds);
        AssertRefusedWith(await RunDirect("ks_raid_tp insertion"), Localize("ks-raid-admin-no-raid"));
        Assert.That(MapOf(mobUid), Is.EqualTo(testMap.MapUid), "the body should not have moved");
    }

    private EntityUid? MapOf(EntityUid uid)
    {
        return SComp<TransformComponent>(uid).MapUid;
    }

    private static bool IsNear(Vector2i tile, Vector2i wanted)
    {
        return Math.Abs(tile.X - wanted.X) <= TeleportSlackTiles && Math.Abs(tile.Y - wanted.Y) <= TeleportSlackTiles;
    }

    private static bool IsInside(Vector2i tile, Box2i bounds)
    {
        return tile.X >= bounds.Left - TeleportSlackTiles && tile.X <= bounds.Right + TeleportSlackTiles
               && tile.Y >= bounds.Bottom - TeleportSlackTiles && tile.Y <= bounds.Top + TeleportSlackTiles;
    }
}
