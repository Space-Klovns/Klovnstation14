using System.Numerics;
using Content.Client._KS14.Sprite;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Shared._KS14.Ladders;
using Content.Shared.Interaction;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Ladders;

/// <summary>
///     Climbing shows a copy of the climber leaving and the climber arriving, and leaves their sprite as it was.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSpriteTransitionSystem))]
public sealed class KsLadderClimbVisualsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestVisualsLadder
  name: test ladder
  components:
  - type: KsLadder
    departure:
      duration: 2
      offset: 0, 0.5
      scale: 0.5, 0.5
      alpha: 0
    arrival:
      duration: 2
      offset: 0, -0.5
      scale: 0.5, 0.5

- type: entity
  id: KsTestVisualsClimber
  name: test climber
  components:
  - type: DoAfter
  - type: Eye
  - type: Sprite
    sprite: _KS14/Structures/Ladders/ladder.rsi
    state: floor
    scale: 1.5, 0.75
    offset: 0.25, 0.125
";

    private readonly EntProtoId _ladder = "KsTestVisualsLadder";
    private readonly EntProtoId _climber = "KsTestVisualsClimber";

    private EntityUid _near;
    private EntityUid _far;
    private EntityUid _climberUid;

    /// <summary>
    ///     A linked pair of ladders, and a climber at the first; the player is the climber, or watches from there.
    /// </summary>
    private async Task SetUpAsync(bool playerClimbs)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _near = SSpawnAtPosition(_ladder, map.GridCoords);
            _far = SSpawnAtPosition(_ladder, map.GridCoords.Offset(new Vector2(3, 0)));
            SEntMan.System<KsLadderSystem>().Link(_near, _far);
            _climberUid = SSpawnAtPosition(_climber, map.GridCoords);

            var viewerUid = playerClimbs ? _climberUid : SSpawnAtPosition(_climber, map.GridCoords.Offset(new Vector2(1, 0)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, viewerUid);
        });
        await RunUntilSynced();
    }

    private async Task ClimbOnServerAsync(EntityUid ladder)
    {
        await Server.WaitPost(() => SEntMan.System<SharedInteractionSystem>().InteractionActivate(_climberUid, ladder,
            checkCanInteract: false, checkUseDelay: false, checkAccess: false, complexInteractions: true));
        await Pair.RunTicksSync(10);
    }

    private int DepartingCopies()
    {
        var count = 0;
        var query = CEntMan.AllEntityQueryEnumerator<KsSpriteTransitionComponent>();
        while (query.MoveNext(out var transitionComponent))
        {
            if (!transitionComponent.Arriving)
                count++;
        }

        return count;
    }

    private Task RunPastAnimationsAsync() => Pair.RunTicksSync(Server.Timing.TickRate * 3);

    [Test]
    public async Task ClimbingAgainMidAnimationLeavesTheSpriteAsItWas()
    {
        await SetUpAsync(playerClimbs: false);
        var clientClimber = ToClientUid(_climberUid);
        Vector2 offset = default, scale = default;
        await Client.WaitPost(() =>
        {
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientClimber);
            (offset, scale) = (spriteComponent.Offset, spriteComponent.Scale);
        });

        await ClimbOnServerAsync(_near);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetComponent<KsSpriteTransitionComponent>(clientClimber, out var transitionComponent)
                && transitionComponent.Arriving, "the climber is shown arriving");
            var frameComponent = CEntMan.GetComponent<KsSpriteFrameOffsetComponent>(clientClimber);
            Assert.That(frameComponent.ScaleContributions, Does.ContainKey(KsSpriteFrameOffset.Transition), "shrunk");
            Assert.That(frameComponent.Contributions, Does.ContainKey(KsSpriteFrameOffset.Transition), "and displaced");
            Assert.That(DepartingCopies(), Is.EqualTo(1), "a copy is shown leaving");
        });

        await ClimbOnServerAsync(_far);
        await RunPastAnimationsAsync();

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<KsSpriteTransitionComponent>(clientClimber), Is.False);
            Assert.That(DepartingCopies(), Is.Zero, "copies are deleted");
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(clientClimber);
            Assert.That(spriteComponent.Scale, Is.EqualTo(scale), "the sprite's own scale is back");
            Assert.That((spriteComponent.Offset - offset).Length(), Is.LessThan(0.0001f), "the sprite's own offset is back");
        });
    }

    [Test]
    public async Task PredictedClimbIsShownOnce()
    {
        await SetUpAsync(playerClimbs: true);

        await Client.WaitPost(() => CEntMan.System<SharedInteractionSystem>().InteractionActivate(ToClientUid(_climberUid), ToClientUid(_near),
            checkCanInteract: false, checkUseDelay: false, checkAccess: false, complexInteractions: true));
        await Client.WaitAssertion(() => Assert.That(DepartingCopies(), Is.EqualTo(1), "shown without waiting for the server"));

        await ClimbOnServerAsync(_near);
        await Client.WaitAssertion(() => Assert.That(DepartingCopies(), Is.EqualTo(1), "and not again when the server tells of it"));
    }
}
