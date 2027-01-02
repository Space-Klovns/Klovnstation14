#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Hallucinations;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared._KS14.Hallucinations;
using Content.Shared.Dataset;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using ServerPrivateHallucinationSystem = Content.Server._KS14.Hallucinations.KsPrivateHallucinationSystem;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     What the one client that is told to perceive something then has, and for how long.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPrivateHallucinationSystem))]
public sealed class KsHallucinationClientTest : KsHallucinationTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string LoopPath = "/Audio/Machines/beep.ogg";
    private const int FloorRadius = 6;

    private readonly ProtoId<KsHallucinationPrototype> _figure = "KsHallucinationTestFigure";
    private readonly ProtoId<KsHallucinationPrototype> _shyFigure = "KsHallucinationTestShy";
    private readonly ProtoId<KsHallucinationPrototype> _briefFigure = "KsHallucinationTestBrief";
    private readonly ProtoId<KsHallucinationPrototype> _loop = "KsHallucinationTestLoop";
    private readonly ProtoId<KsHallucinationPrototype> _line = "KsHallucinationTestLine";
    private readonly ProtoId<KsHallucinationPrototype> _figureLine = "KsHallucinationTestFigureLine";
    private readonly ProtoId<KsHallucinationPrototype> _soundedLine = "KsHallucinationTestSoundedLine";
    private readonly ProtoId<KsHallucinationPrototype> _soundedFigureLine = "KsHallucinationTestSoundedFigureLine";
    private readonly ProtoId<KsHallucinationPrototype> _soundedCreditedLine = "KsHallucinationTestSoundedCredited";
    private readonly ProtoId<LocalizedDatasetPrototype> _lines = "SpaceVillainVerbsFight";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  id: KsHallucinationTestFigureEntity
  parent: KsBasePrivateFigure

- type: entity
  id: KsHallucinationTestShyEntity
  parent: KsBasePrivateFigure
  components:
  - type: KsPrivateFigure
    vanishWithin: 1
    facePlayer: true

- type: ksHallucination
  id: KsHallucinationTestFigure
  kind: !type:KsFigureHallucination
    figure: KsHallucinationTestFigureEntity
    lifetime: 1000
    placement:
      minDistance: 2
      maxDistance: 4

- type: ksHallucination
  id: KsHallucinationTestShy
  kind: !type:KsFigureHallucination
    figure: KsHallucinationTestShyEntity
    lifetime: 1000
    placement:
      minDistance: 2
      maxDistance: 3

- type: ksHallucination
  id: KsHallucinationTestBrief
  kind: !type:KsFigureHallucination
    figure: KsHallucinationTestFigureEntity
    lifetime: 2

- type: ksHallucination
  id: KsHallucinationTestLoop
  kind: !type:KsSoundHallucination
    sound:
      path: {LoopPath}
      params:
        loop: true

- type: ksHallucination
  id: KsHallucinationTestLine
  kind: !type:KsSpeechHallucination
    lines: SpaceVillainVerbsFight

- type: ksHallucination
  id: KsHallucinationTestFigureLine
  kind: !type:KsSpeechHallucination
    lines: SpaceVillainVerbsFight
    source: Figure
    figure:
      figure: KsHallucinationTestFigureEntity
      lifetime: 1000

- type: ksHallucination
  id: KsHallucinationTestSoundedLine
  kind: !type:KsSpeechHallucination
    lines: SpaceVillainVerbsFight
    sound:
      path: {LoopPath}
      params:
        loop: true

- type: ksHallucination
  id: KsHallucinationTestSoundedFigureLine
  kind: !type:KsSpeechHallucination
    lines: SpaceVillainVerbsFight
    source: Figure
    figure:
      figure: KsHallucinationTestFigureEntity
      lifetime: 1000
      placement:
        minDistance: 2
        maxDistance: 4
    sound:
      path: {LoopPath}
      params:
        loop: true

- type: ksHallucination
  id: KsHallucinationTestSoundedCredited
  kind: !type:KsSpeechHallucination
    lines: SpaceVillainVerbsFight
    source: RealPlayer
    sound:
      path: {LoopPath}
      params:
        loop: true
";

    private List<ChatMessageSeen> ChatLines => Client.ResolveDependency<IUserInterfaceManager>()
        .GetUIController<ChatUIController>()
        .History
        .Select(entry => new ChatMessageSeen(entry.Msg.Message, entry.Msg.SenderEntity))
        .ToList();

    private readonly record struct ChatMessageSeen(string Message, NetEntity Sender);

    [TestCase(true)]
    [TestCase(false)]
    public async Task WhatWasSpawnedGoesWhenThePlayerLeaves(bool moved)
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);
        var player = await SpawnAsync(At(Zone), ServerSession);

        await SendAsync(ServerSession!, _figure);
        await SendAsync(ServerSession!, _loop);
        await AssertPerceivedAsync(figures: 1, sounds: 1, "nothing to clean up");

        if (moved)
        {
            await MoveAsync(player, At(Outside));
        }
        else
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, null));
            await Pair.RunTicksSync(3);
        }

        await AssertPerceivedAsync(figures: 0, sounds: 0, "left behind");
    }

    [Test]
    public async Task SecondClientGetsNothing()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);
        var victimSession = await Server.AddDummySession("KsHallucinationVictim");
        await SpawnAsync(At(Zone), victimSession);
        await SpawnAsync(At(Zone, 0.2f), ServerSession);

        var before = ChatLines.Count;
        await SendAsync(victimSession, _figure);
        await SendAsync(victimSession, _loop);
        await SendAsync(victimSession, _line);

        Assert.That(Received, Is.Empty, "the bystander was sent another player's hallucination");
        await AssertPerceivedAsync(figures: 0, sounds: 0, "the bystander perceives another player's hallucination");
        await Client.WaitAssertion(() => Assert.That(LinesSince(before), Is.Empty));

        await SendAsync(ServerSession!, _figure);
        await SendAsync(ServerSession!, _loop);
        await SendAsync(ServerSession!, _line);

        await AssertPerceivedAsync(figures: 1, sounds: 1, "the control: the player it is meant for");
        await Client.WaitAssertion(() => Assert.That(LinesSince(before), Has.Count.EqualTo(1)));
    }

    [Test]
    public async Task LineFromAnUnknownSpeakerIsDropped()
    {
        await SetUpMapsAsync();
        var player = await SpawnAsync(At(Zone), ServerSession);
        var line = SProtoMan.Index(_lines).Values[0];

        var before = ChatLines.Count;
        await SendLineAsync(new NetEntity(int.MaxValue / 2));
        await Client.WaitAssertion(() => Assert.That(LinesSince(before), Is.Empty, "credited to nobody known"));
        await AssertPerceivedAsync(figures: 0, sounds: 0, "a dropped line was heard");

        await SendLineAsync(SEntMan.GetNetEntity(player));
        await Client.WaitAssertion(() =>
        {
            var seen = LinesSince(before);
            Assert.That(seen, Has.Count.EqualTo(1), "the control: a speaker the client knows");
            Assert.That(seen[0].Sender, Is.EqualTo(SEntMan.GetNetEntity(player)));
        });
        await AssertPerceivedAsync(figures: 0, sounds: 1, "the control: the shown line's sound");

        async Task SendLineAsync(NetEntity speaker)
        {
            await Server.WaitPost(() => SEntMan.EntityNetManager!.SendSystemNetworkMessage(
                new KsPrivateHallucinationEvent(_soundedCreditedLine, line, speaker),
                ServerSession!.Channel));
            await Pair.RunTicksSync(5);
        }
    }

    [Test]
    public async Task FigureSaysItsLine()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);
        await SpawnAsync(At(Zone), ServerSession);

        var before = ChatLines.Count;
        await SendAsync(ServerSession!, _figureLine);

        await Client.WaitAssertion(() =>
        {
            var figureUid = Figures().Single();
            var seen = LinesSince(before);
            Assert.That(seen, Has.Count.EqualTo(1));
            Assert.That(seen[0].Sender, Is.EqualTo(CEntMan.GetNetEntity(figureUid)));
        });
    }

    [Test]
    public async Task LineSoundWithoutASpeakerHasNoPositionAndIsCleanedUp()
    {
        await SetUpMapsAsync();
        var player = await SpawnAsync(At(Zone), ServerSession);

        await SendAsync(ServerSession!, _soundedLine);
        await AssertPerceivedAsync(figures: 0, sounds: 1, "the line's sound");
        await Client.WaitAssertion(() => Assert.That(LineSounds().Single().Comp.Global, Is.True, "has a position"));

        await MoveAsync(player, At(Outside));
        await AssertPerceivedAsync(figures: 0, sounds: 0, "the line's sound was left behind");
    }

    [Test]
    public async Task LineSoundComesFromTheSpeaker()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);
        await SpawnAsync(At(Zone), ServerSession);

        await SendAsync(ServerSession!, _soundedFigureLine);

        await Client.WaitAssertion(() =>
        {
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            var sound = LineSounds().Single();
            Assert.That(sound.Comp.Global, Is.False, "has no position");

            var offset = transformSystem.GetWorldPosition(sound.Owner) - transformSystem.GetWorldPosition(Figures().Single());
            Assert.That(offset.Length(), Is.LessThan(0.01f), "not where the speaker is");
        });
    }

    private List<Entity<AudioComponent>> LineSounds()
    {
        var sounds = new List<Entity<AudioComponent>>();
        var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audioComponent))
        {
            if (audioComponent.FileName == LoopPath)
                sounds.Add((uid, audioComponent));
        }

        return sounds;
    }

    [Test]
    public async Task FigureFacesThePlayerAndVanishesWhenApproached()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, FloorRadius);
        var player = await SpawnAsync(At(Zone), ServerSession);
        await SendAsync(ServerSession!, _shyFigure);

        var figurePosition = Vector2.Zero;
        await Client.WaitAssertion(() =>
        {
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            figurePosition = transformSystem.GetWorldPosition(Figures().Single());
        });

        // Somewhere else, but not close.
        await MoveAsync(player, new(Zone.Grid, figurePosition + new Vector2(1.5f, 1.5f)));
        await Pair.RunTicksSync(Pair.SecondsToTicks(1f));
        await Client.WaitAssertion(() =>
        {
            var rotation = CEntMan.System<SharedTransformSystem>().GetWorldRotation(Figures().Single());
            var expected = new Vector2(1.5f, 1.5f).ToWorldAngle();
            Assert.That(Angle.ShortestDistance(rotation, expected).Degrees, Is.EqualTo(0).Within(1), "not facing the player");
        });

        await MoveAsync(player, new(Zone.Grid, figurePosition + new Vector2(0.5f, 0f)));
        await Pair.RunTicksSync(Pair.SecondsToTicks(1f));
        await Client.WaitAssertion(() => Assert.That(Figures(), Is.Empty, "still there up close"));
    }

    [Test]
    public async Task FigureFadesAndGoesAfterItsLifetime()
    {
        await SetUpMapsAsync();
        await LayFloorAsync(Zone, 8);
        await SpawnAsync(At(Zone), ServerSession);
        await SendAsync(ServerSession!, _briefFigure);

        var lowestAlpha = 1f;
        var present = true;
        for (var tick = 0; present && tick < Pair.SecondsToTicks(10f); tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                var figures = Figures();
                present = figures.Count > 0;
                if (present)
                    lowestAlpha = System.MathF.Min(lowestAlpha, CEntMan.GetComponent<SpriteComponent>(figures[0]).Color.A);
            });
        }

        Assert.Multiple(() =>
        {
            Assert.That(present, Is.False, "outlived its lifetime");
            Assert.That(lowestAlpha, Is.LessThan(0.5f), "did not fade");
        });
    }

    private async Task SendAsync(ICommonSession session, ProtoId<KsHallucinationPrototype> id)
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<ServerPrivateHallucinationSystem>().TrySend(session, id), Is.True));
        await Pair.RunTicksSync(5);
    }

    private List<ChatMessageSeen> LinesSince(int count)
    {
        var lines = CProtoMan.Index(_lines).Values.Select(id => Client.ResolveDependency<ILocalizationManager>().GetString(id)).ToHashSet();
        return ChatLines.Skip(count).Where(seen => lines.Contains(seen.Message)).ToList();
    }

    private List<EntityUid> Figures()
    {
        var figures = new List<EntityUid>();
        var query = CEntMan.AllEntityQueryEnumerator<KsPrivateFigureComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            figures.Add(uid);
        }

        return figures;
    }

    /// <summary>
    ///     Found by what they are rather than by our own marker, so that one that was never marked still counts.
    /// </summary>
    private async Task AssertPerceivedAsync(int figures, int sounds, string because)
    {
        await Client.WaitAssertion(() =>
        {
            var playing = 0;
            var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out _, out var audioComponent))
            {
                if (audioComponent.FileName == LoopPath)
                    playing++;
            }

            Assert.Multiple(() =>
            {
                Assert.That(Figures(), Has.Count.EqualTo(figures), $"figures: {because}");
                Assert.That(playing, Is.EqualTo(sounds), $"sounds: {because}");
            });
        });
    }
}
