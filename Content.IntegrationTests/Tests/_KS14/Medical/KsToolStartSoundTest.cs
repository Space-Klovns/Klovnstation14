#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.DoAfter;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.IntegrationTests.Tests._KS14.Medical;

[Serializable, NetSerializable]
public sealed partial class KsTestToolStartSoundDoAfterEvent : SimpleDoAfterEvent;

/// <summary>
///     A tool with <c>ksSoundOnStart</c> plays its use sound once, as the work starts, and not again as it ends.
///         Surgery plays each step's sound as the step starts.
/// </summary>
[TestOf(typeof(SharedToolSystem))]
public sealed class KsToolStartSoundTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestStartSoundTarget
  components:
  - type: Transform

- type: entity
  id: KsTestStartSoundTool
  components:
  - type: Item
  - type: Tool
    qualities:
    - Screwing
    ksSoundOnStart: true
    useSound:
      path: /Audio/_KS14/Handling/surgery/hemostat1.ogg

- type: entity
  id: KsTestEndSoundTool
  components:
  - type: Item
  - type: Tool
    qualities:
    - Screwing
    useSound:
      path: /Audio/_KS14/Handling/surgery/hemostat1.ogg
";

    private const string SoundPath = "/Audio/_KS14/Handling/surgery/hemostat1.ogg";
    private readonly ProtoId<ToolQualityPrototype> _screwing = "Screwing";
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    private void NotePlaying(HashSet<EntityUid> playing)
    {
        var query = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audioComponent))
        {
            if (audioComponent.FileName == SoundPath)
                playing.Add(uid);
        }
    }

    /// <summary>
    ///     How many sounds of the tool's file have played by just after the work started, and by well after it ended.
    ///         They're short, so each tick's are noted rather than counting what's left at the end.
    /// </summary>
    private async Task<(int AtStart, int AtEnd)> UseToolAndCount(string toolProto)
    {
        await SpawnTarget("KsTestStartSoundTarget");
        var toolNetEntity = await PlaceInHands(toolProto);
        var playing = new HashSet<EntityUid>();

        await Server.WaitPost(() =>
        {
            var started = ToolSys.UseTool(SEntMan.GetEntity(toolNetEntity), SPlayer, STarget, Delay, [_screwing],
                new KsTestToolStartSoundDoAfterEvent(), out _);
            Assert.That(started, Is.True);
        });
        await Server.WaitPost(() => NotePlaying(playing));
        await RunTicks(2);
        await Server.WaitPost(() => NotePlaying(playing));
        var atStart = playing.Count;

        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1));
        var ticks = (int)((Delay.TotalSeconds + 1) * STiming.TickRate);
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => NotePlaying(playing));
        }

        Assert.That(ActiveDoAfters.Count(), Is.Zero, "the tool use should have finished");
        return (atStart, playing.Count);
    }

    [Test]
    public async Task StartSoundPlaysOnceAtTheStart()
    {
        var (atStart, total) = await UseToolAndCount("KsTestStartSoundTool");
        Assert.Multiple(() =>
        {
            Assert.That(atStart, Is.EqualTo(1), "the sound should play as the work starts");
            Assert.That(total, Is.EqualTo(1), "and not again as it ends");
        });
    }

    [Test]
    public async Task ToolWithoutTheFlagPlaysAtTheEnd()
    {
        var (atStart, total) = await UseToolAndCount("KsTestEndSoundTool");
        Assert.Multiple(() =>
        {
            Assert.That(atStart, Is.Zero, "nothing plays as the work starts");
            Assert.That(total, Is.EqualTo(1), "it plays as it ends");
        });
    }
}
