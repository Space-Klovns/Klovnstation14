#nullable enable
using Content.Client.Sprite;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Sprite;

/// <summary>
///     <see cref="SpriteFadeSystem"/>: what covers the player fades, only if it can, and comes back once it doesn't.
/// </summary>
[TestFixture]
[TestOf(typeof(SpriteFadeSystem))]
public sealed class KsSpriteFadeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = false };

    private readonly EntProtoId _viewer = "KsSpriteFadeTestViewer";
    private readonly EntProtoId _cover = "KsSpriteFadeTestCover";
    private readonly EntProtoId _solidCover = "KsSpriteFadeTestSolidCover";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsSpriteFadeTestViewer
  components:
  - type: Sprite
    sprite: Objects/Decoration/Flora/flora_trees.rsi
    state: tree01
    drawdepth: Mobs

- type: entity
  id: KsSpriteFadeTestSolidCover
  components:
  - type: Sprite
    sprite: Objects/Decoration/Flora/flora_trees.rsi
    state: tree01
    drawdepth: Overdoors
  - type: Clickable
    bounds:
      all: -1,-1,1,1

- type: entity
  parent: KsSpriteFadeTestSolidCover
  id: KsSpriteFadeTestCover
  components:
  - type: SpriteFade
";

    [Test]
    public async Task OnlyFadeableCoverFadesAndOnlyWhileCovering()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid viewer = default, cover = default, solidCover = default;
        await Server.WaitPost(() =>
        {
            viewer = SEntMan.SpawnEntity(_viewer, coordinates);
            cover = SEntMan.SpawnEntity(_cover, coordinates);
            solidCover = SEntMan.SpawnEntity(_solidCover, coordinates);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, viewer);
        });
        await Pair.RunTicksSync(15);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<FadingSpriteComponent>(Pair.ToClientUid(cover)), Is.True,
                "What covers the player and can fade did not.");
            Assert.That(CEntMan.HasComponent<FadingSpriteComponent>(Pair.ToClientUid(solidCover)), Is.False,
                "Something without SpriteFade faded.");
        });

        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>()
            .SetWorldPosition(cover, coordinates.Position + new System.Numerics.Vector2(10f, 0f)));
        await Pair.RunTicksSync(90);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<FadingSpriteComponent>(Pair.ToClientUid(cover)), Is.False,
                "What no longer covers the player stayed faded.");
        });
    }
}
