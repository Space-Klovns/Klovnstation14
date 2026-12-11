#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Announcements;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.PopupLocalization;
using NUnit.Framework;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Map;
using System.Numerics;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The colour and sound of each of the raid facility's announcements (mechanism test, on a rule of its own): an
///         announcement with a style is made with it, a field its style leaves out and an announcement with no style
///         are the announcer's own.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidAnnouncementSystem))]
public sealed class KsRaidAnnouncementStyleTest : GameTest
{
    private readonly EntProtoId _observer = "MobObserver";
    private readonly EntProtoId _rule = "KsTestExtractionRuleStyledAnnouncing";

    // Real message ids, so that the client can format what it hears.
    private const string FullStyleA = "ks-extraction-announce-power-lost";
    private const string FullStyleB = "ks-extraction-announce-override-lifted";
    private const string ColorOnlyStyle = "ks-extraction-announce-power-restored-remote";
    private const string NoStyle = "ks-extraction-announce-purge-now";

    private const string OwnSound = "/Audio/Misc/delta.ogg";
    private const string SoundA = "/Audio/Misc/notice1.ogg";
    private const string SoundB = "/Audio/_KS14/Announcements/announce_dig.ogg";

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestExtractionRulePowered
  id: KsTestExtractionRuleStyledAnnouncing
  components:
  - type: KsRaidAnnouncer
    sound:
      path: /Audio/Misc/delta.ogg
    color: '#0000ff'
    styles:
      ks-extraction-announce-power-lost:
        color: '#ff0000'
        volume: 4
        sound:
          path: /Audio/Misc/notice1.ogg
      ks-extraction-announce-override-lifted:
        color: '#00ff00'
        sound:
          path: /Audio/_KS14/Announcements/announce_dig.ogg
      ks-extraction-announce-power-restored-remote:
        color: '#ffff00'
";

    private KsAnnouncementProbeSystem Probe => Client.System<KsAnnouncementProbeSystem>();

    private EntityUid _raidMapUid;

    [SetUp]
    public async Task EnterRaid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        _raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() =>
        {
            KsRaidTestHelpers.SleepNpcs(Pair, _raidMapUid);
            var actor = SEntMan.SpawnEntity(_observer, new EntityCoordinates(_raidMapUid, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, actor);
        });
        await RunUntilSynced();
        await Pair.RunTicksSync(SettleTicks);
        await Client.WaitPost(() => Probe.Records.Clear());
    }

    /// <summary>
    ///     Announces <paramref name="messageId"/> and returns the colour it reached the client with and the sound (file
    ///         and volume) that started with it.
    /// </summary>
    private async Task<(Color? Color, string File, float Volume)> AnnounceAndHear(string messageId)
    {
        var before = new HashSet<EntityUid>();
        var file = string.Empty;
        var volume = 0f;
        await Server.WaitPost(() =>
        {
            foreach (var audio in SEntMan.AllEntities<AudioComponent>())
                before.Add(audio.Owner);
            Assert.That(Server.System<KsRaidAnnouncementSystem>().Announce(_raidMapUid, KsPopupMessage.Create(messageId)), Is.True);

            var started = SEntMan.AllEntities<AudioComponent>().Where(audio => !before.Contains(audio.Owner)).ToList();
            Assert.That(started, Has.Count.EqualTo(1), "one sound with the announcement");
            file = started[0].Comp.FileName;
            volume = started[0].Comp.Params.Volume;
        });
        await Pair.RunTicksSync(SettleTicks);

        var records = Probe.Records.Where(record => record.Message.Id == messageId).ToList();
        Assert.That(records, Has.Count.EqualTo(1), $"{messageId} should reach the client once");
        return (records[0].Color, file, volume);
    }

    [Test]
    public async Task EachAnnouncementHasItsOwnColourAndSound()
    {
        var a = await AnnounceAndHear(FullStyleA);
        Assert.That(a.Color, Is.EqualTo(Color.FromHex("#ff0000")));
        Assert.That(a.File, Is.EqualTo(SoundA));
        Assert.That(a.Volume, Is.EqualTo(4f).Within(0.01f), "its volume");

        var b = await AnnounceAndHear(FullStyleB);
        Assert.That(b.Color, Is.EqualTo(Color.FromHex("#00ff00")));
        Assert.That(b.File, Is.EqualTo(SoundB));
        Assert.That(b.Volume, Is.Not.EqualTo(4f).Within(0.01f), "a style with no volume is at the default");
    }

    [Test]
    public async Task AFieldItsStyleLeavesOutIsTheAnnouncersOwn()
    {
        var heard = await AnnounceAndHear(ColorOnlyStyle);
        Assert.That(heard.Color, Is.EqualTo(Color.FromHex("#ffff00")), "the style's colour");
        Assert.That(heard.File, Is.EqualTo(OwnSound), "the announcer's sound");
    }

    [Test]
    public async Task AnAnnouncementWithNoStyleIsTheAnnouncersOwn()
    {
        var heard = await AnnounceAndHear(NoStyle);
        Assert.That(heard.Color, Is.EqualTo(Color.FromHex("#0000ff")));
        Assert.That(heard.File, Is.EqualTo(OwnSound));
    }
}
