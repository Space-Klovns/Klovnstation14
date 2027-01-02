#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Examine;
using Content.Client._KS14.Sprite;
using Content.Client.Examine;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.CloneLocalVisuals;
using Content.Shared._KS14.Examine;
using Robust.Client.GameObjects;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Examine;

/// <summary>
///     What something with a <see cref="KsExamineReactionComponent"/> does on the client that examined it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExamineReactionSystem))]
public sealed class KsExamineReactionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string SoundPath = "/Audio/Machines/beep.ogg";
    private const string UsualState = "melt";
    private const string ReactionState = "consider";

    // Whole numbers, as constant strings can't hold others.
    private const string Duration = "1";
    private const string Cooldown = "3";
    private const string VanishAfter = "1";
    private const string Shake = "1";

    private static readonly Vector2 UsualOffset = new(0f, 0.5f);

    private readonly EntProtoId _shaker = "KsExamineReactionTestShaker";
    private readonly EntProtoId _vanisher = "KsExamineReactionTestVanisher";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  id: KsExamineReactionTestShaker
  components:
  - type: Sprite
    offset: 0, 0.5
  - type: CloneLocalVisuals
    displacement:
      sizeMaps:
        32:
          sprite: _KS14/Effects/Displacement/dust.rsi
          state: {UsualState}
  - type: KsExamineReaction
    duration: {Duration}
    cooldown: {Cooldown}
    shake: {Shake}
    sound:
      path: {SoundPath}
    displacement:
      sizeMaps:
        32:
          sprite: _KS14/Effects/Displacement/dust.rsi
          state: {ReactionState}

- type: entity
  id: KsExamineReactionTestVanisher
  components:
  - type: Sprite
  - type: KsExamineReaction
    vanishAfter: {VanishAfter}
";

    private static float DurationSeconds => float.Parse(Duration);
    private static float CooldownSeconds => float.Parse(Cooldown);
    private static float VanishAfterSeconds => float.Parse(VanishAfter);

    [Test]
    public async Task ShakesAndIsDisplacedForItsDurationOnly()
    {
        var uid = await SpawnOnClientAsync(_shaker);
        await ExamineAsync(uid);

        var farthest = 0f;
        for (var tick = 0; tick < Pair.SecondsToTicks(DurationSeconds / 2f); tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => farthest = System.MathF.Max(farthest, ShakeOf(uid).Length()));
        }

        await Client.WaitAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(farthest, Is.GreaterThan(0.5f).And.LessThanOrEqualTo(float.Parse(Shake) + 0.001f), "how far it was thrown");
            Assert.That(DisplacementStateOf(uid), Is.EqualTo(ReactionState), "mid-reaction");
        }));

        await Pair.RunTicksSync(Pair.SecondsToTicks(DurationSeconds));
        await AssertSettledAsync(uid, "after the reaction");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task IsPutBackWhenTheReactionIsCutShort(bool wholeComponent)
    {
        var uid = await SpawnOnClientAsync(_shaker);
        await ExamineAsync(uid);
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() =>
        {
            Assert.That(DisplacementStateOf(uid), Is.EqualTo(ReactionState), "the control: it is reacting");
            Assert.That(ShakeOf(uid), Is.Not.EqualTo(Vector2.Zero), "the control: it is shaking");

            if (wholeComponent)
                CEntMan.RemoveComponent<KsExamineReactionComponent>(uid);
            else
                CEntMan.RemoveComponent<KsExamineReactionPlaybackComponent>(uid);
        });

        await Pair.RunTicksSync(3);
        await AssertSettledAsync(uid, "after it was cut short");
    }

    [Test]
    public async Task ReactsAgainOnlyAfterTheCooldown()
    {
        var uid = await SpawnOnClientAsync(_shaker);
        var heard = new HashSet<EntityUid>();

        // Over and over, during the reaction and for a while after it.
        for (var elapsed = 0f; elapsed < CooldownSeconds * 0.75f; elapsed += CooldownSeconds / 12f)
        {
            await ExamineAsync(uid);
            await CollectSoundsAsync(heard);
            await Pair.RunTicksSync(Pair.SecondsToTicks(CooldownSeconds / 12f));
        }

        Assert.That(heard, Has.Count.EqualTo(1), "sounds while cooling down");

        await Pair.RunTicksSync(Pair.SecondsToTicks(CooldownSeconds));
        await ExamineAsync(uid);
        await CollectSoundsAsync(heard);
        Assert.That(heard, Has.Count.EqualTo(2), "sounds once it had cooled down");
    }

    [Test]
    public async Task OnlyTheExaminerPerceivesIt()
    {
        var uid = await SpawnOnServerAsync(_shaker);
        await ExamineAsync(Pair.ToClientUid(uid));
        await Pair.RunTicksSync(5);

        var heard = new HashSet<EntityUid>();
        await CollectSoundsAsync(heard);
        Assert.That(heard, Has.Count.EqualTo(1), "the control: the examiner hears it");

        await Server.WaitAssertion(() =>
        {
            var query = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out _, out var audioComponent))
            {
                Assert.That(audioComponent.FileName, Is.Not.EqualTo(SoundPath), "the server plays it");
            }
        });
    }

    [Test]
    public async Task VanishesLateEnoughToBeRead()
    {
        var uid = await SpawnOnClientAsync(_vanisher);
        await ExamineAsync(uid);

        await Pair.RunTicksSync(Pair.SecondsToTicks(VanishAfterSeconds * 0.75f));
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(uid), Is.True, "gone at once");
            Assert.That(CEntMan.GetComponent<SpriteComponent>(uid).Color.A, Is.EqualTo(1f), "fading at once");
        });

        await Pair.RunTicksSync(Pair.SecondsToTicks(VanishAfterSeconds + 1f));
        await Client.WaitAssertion(() => Assert.That(CEntMan.EntityExists(uid), Is.False, "still there"));
    }

    [Test]
    public async Task SomethingTheServerMadeDoesNotVanish()
    {
        var uid = Pair.ToClientUid(await SpawnOnServerAsync(_vanisher));
        await ExamineAsync(uid);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.HasComponent<KsExamineReactionPlaybackComponent>(uid), Is.True, "the control: it reacts"));

        await Pair.RunTicksSync(Pair.SecondsToTicks(VanishAfterSeconds + 1f));
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.EntityExists(uid), Is.True, "deleted on the client");
            Assert.That(CEntMan.HasComponent<TimedDespawnComponent>(uid), Is.False, "the client means to delete it");
        });
    }

    /// <summary>
    ///     Something everyone has, with the client's player next to it.
    /// </summary>
    private async Task<EntityUid> SpawnOnServerAsync(EntProtoId prototype)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(prototype, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, SEntMan.SpawnEntity(null, testMap.GridCoords));
        });
        await Pair.RunTicksSync(5);
        return uid;
    }

    /// <summary>
    ///     Something only the client has, where its player is.
    /// </summary>
    private async Task<EntityUid> SpawnOnClientAsync(EntProtoId prototype)
    {
        var besideUid = Pair.ToClientUid(await SpawnOnServerAsync(_vanisher));
        EntityUid uid = default;
        await Client.WaitPost(() =>
            uid = CEntMan.SpawnAttachedTo(prototype, CEntMan.GetComponent<TransformComponent>(besideUid).Coordinates));
        await Pair.RunTicksSync(1);
        return uid;
    }

    private async Task ExamineAsync(EntityUid uid)
    {
        await Client.WaitPost(() => CEntMan.System<ExamineSystem>().DoExamine(uid));
    }

    private Vector2 ShakeOf(EntityUid uid)
    {
        return CEntMan.System<KsSpriteFrameOffsetSystem>().GetContribution(uid, KsSpriteFrameOffset.ExamineReaction);
    }

    private string? DisplacementStateOf(EntityUid uid)
    {
        return CEntMan.GetComponent<CloneLocalVisualsComponent>(uid).Displacement!.SizeMaps[32].State;
    }

    private async Task AssertSettledAsync(EntityUid uid, string when)
    {
        await Client.WaitAssertion(() => Assert.Multiple(() =>
        {
            var strayed = CEntMan.GetComponent<SpriteComponent>(uid).Offset - UsualOffset;
            Assert.That(strayed.Length(), Is.LessThan(0.001f), $"offset {when}");
            Assert.That(ShakeOf(uid), Is.EqualTo(Vector2.Zero), $"shake {when}");
            Assert.That(DisplacementStateOf(uid), Is.EqualTo(UsualState), $"displacement {when}");
        }));
    }

    private async Task CollectSoundsAsync(HashSet<EntityUid> heard)
    {
        await Client.WaitPost(() =>
        {
            var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out var uid, out var audioComponent))
            {
                if (audioComponent.FileName == SoundPath)
                    heard.Add(uid);
            }
        });
    }
}
