#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.NightVision;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.NightVision;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.NightVision;

/// <summary>
///     How night vision that belongs to a body comes and goes as the player moves in and out of it. One that fades never
///         wipes the screen as goggles do.
/// </summary>
[TestFixture]
[TestOf(typeof(PhosphorNightVisionSystem))]
public sealed class KsNightVisionFadeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string PlainBody = "KsTestNightVisionPlainBody";
    private const string FadingBody = "KsTestNightVisionFadingBody";
    private const string WipingBody = "KsTestNightVisionWipingBody";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  id: {PlainBody}
  components:
  - type: Eye

- type: entity
  parent: {PlainBody}
  id: {FadingBody}
  components:
  - type: PhosphorNightVision
    enabled: true
    animation: Fade

- type: entity
  parent: {PlainBody}
  id: {WipingBody}
  components:
  - type: PhosphorNightVision
    enabled: true
";

    [Test]
    public async Task AFadingBodyFadesInAndOutWithoutAWipe()
    {
        await EnterAndRecord(PlainBody);

        var entering = await EnterAndRecord(FadingBody);
        AssertFades(entering);
        Assert.That(entering.Last().Strength, Is.EqualTo(1f), $"It never got all the way in: {Describe(entering)}");
        Assert.That(entering.Select(frame => frame.Strength), Is.Ordered, $"It should only grow stronger: {Describe(entering)}");

        var leaving = await EnterAndRecord(PlainBody);
        AssertFades(leaving);
        Assert.That(leaving.Last().Strength, Is.EqualTo(0f), $"It never went all the way out: {Describe(leaving)}");
        Assert.That(leaving.Select(frame => frame.Strength), Is.Ordered.Descending, $"It should only grow weaker: {Describe(leaving)}");
    }

    [Test]
    public async Task TheImageStaysUpFromOneFadingBodyToTheNext()
    {
        await EnterAndRecord(FadingBody);
        var moving = await EnterAndRecord(FadingBody);
        Assert.That(moving.Select(frame => frame.Strength).Min(), Is.GreaterThan(0.8f), $"The image dipped on the way: {Describe(moving)}");
    }

    [Test]
    public async Task ABodyWipesUnlessToldToFade()
    {
        await EnterAndRecord(PlainBody);
        var entering = await EnterAndRecord(WipingBody);
        Assert.That(entering.Select(frame => frame.Pass), Does.Contain(PhosphorNightVisionPass.Wipe));
        Assert.That(entering.Select(frame => frame.Strength), Is.All.AnyOf(0f, 1f), "A wipe swaps the image in whole.");
    }

    /// <summary>
    ///     The Flood sees in the dark by itself, and wears no goggles.
    /// </summary>
    [TestCase("KsFloodInfector")]
    [TestCase("KsFloodCombat")]
    [TestCase("KsFloodConstructor")]
    [TestCase("KsFloodOverseer")]
    public async Task TheFloodsNightVisionFades(string form)
    {
        await EnterAndRecord(PlainBody);
        AssertFades(await EnterAndRecord(form));
        AssertFades(await EnterAndRecord(PlainBody));
    }

    private static void AssertFades(List<(PhosphorNightVisionPass Pass, float Strength)> frames)
    {
        Assert.That(frames.Select(frame => frame.Pass), Does.Not.Contain(PhosphorNightVisionPass.Wipe), $"It wiped the screen: {Describe(frames)}");
        Assert.That(frames.Any(frame => frame.Pass == PhosphorNightVisionPass.Image && frame.Strength is > 0f and < 1f), Is.True,
            $"It never showed partway: {Describe(frames)}");
    }

    private static string Describe(List<(PhosphorNightVisionPass Pass, float Strength)> frames)
        => string.Join(", ", frames.Select(frame => $"{frame.Pass} {frame.Strength:0.00}"));

    /// <summary>
    ///     Puts the player into a new body, and records what their own view gets each tick from then until any animation
    ///         is long over.
    /// </summary>
    private async Task<List<(PhosphorNightVisionPass Pass, float Strength)>> EnterAndRecord(string bodyPrototype)
    {
        var testMap = Pair.TestMap ?? await Pair.CreateTestMap();
        var bodyUid = EntityUid.Invalid;

        // The body reaches the client first, as one that is already about does.
        await Server.WaitPost(() => bodyUid = SEntMan.SpawnAtPosition(bodyPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f)));
        await Pair.RunTicksSync(5);
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, bodyUid));

        var frames = new List<(PhosphorNightVisionPass Pass, float Strength)>();
        for (var tick = 0; tick < Server.Resolve<IGameTiming>().TickRate * 2; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                if (Client.Session?.AttachedEntity is not { } viewerUid || viewerUid != Pair.ToClientUid(bodyUid))
                    return;

                var nightVisionSystem = Client.System<PhosphorNightVisionSystem>();
                var eye = CEntMan.GetComponent<EyeComponent>(viewerUid).Eye;
                var curTime = Client.Resolve<IGameTiming>().CurTime;
                frames.Add((
                    nightVisionSystem.GetPass(PhosphorNightVisionOverlay.ShaderSpace, eye, eye.Position.MapId, curTime),
                    nightVisionSystem.GetImageStrength(curTime)));
            });
        }

        Assert.That(frames, Is.Not.Empty, "The player never got into the body.");
        return frames;
    }
}
