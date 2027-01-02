#nullable enable
using System.Linq;
using Content.Client._KS14.Anchorless.Systems;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Anchorless.Components;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Anchorless;

/// <summary>
///     Leaving the horror form puts every sprite layer back as it was, hidden ones staying hidden.
/// </summary>
[TestFixture]
[TestOf(typeof(AnchorlessHorrorVisualSystem))]
public sealed class KsHorrorVisualTest : GameTest
{
    private readonly EntProtoId _subject = "KsHorrorVisualTestSubject";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsHorrorVisualTestSubject
  components:
  - type: Sprite
    sprite: _KS14/Mobs/Anchorless/horror.rsi
    layers:
    - state: horror
    - state: horror
      visible: false
  - type: AnchorlessHorrorVisual
";

    [Test]
    public async Task LeavingTheFormRestoresTheLayers()
    {
        var testMap = await Pair.CreateTestMap();
        await Client.WaitAssertion(() =>
        {
            var uid = CEntMan.SpawnEntity(_subject, new MapCoordinates(default, testMap.MapId));
            var visualComponent = CEntMan.GetComponent<AnchorlessHorrorVisualComponent>(uid);
            var spriteComponent = CEntMan.GetComponent<SpriteComponent>(uid);

            var ev = new Robust.Shared.Analyzers.AfterAutoHandleStateEvent(null!);
            visualComponent.HorrorForm = true;
            CEntMan.EventBus.RaiseComponentEvent(uid, visualComponent, ref ev);
            Assert.That(spriteComponent.AllLayers.Take(2).Select(layer => layer.Visible), Is.EqualTo(new[] { false, false }));

            visualComponent.HorrorForm = false;
            CEntMan.EventBus.RaiseComponentEvent(uid, visualComponent, ref ev);
            Assert.That(spriteComponent.AllLayers.Select(layer => layer.Visible), Is.EqualTo(new[] { true, false }));
            Assert.That(CEntMan.HasComponent<AnchorlessHorrorHiddenLayersComponent>(uid), Is.False);
        });
    }
}
