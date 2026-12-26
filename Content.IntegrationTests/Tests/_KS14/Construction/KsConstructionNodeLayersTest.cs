#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Construction.NodeLayers;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Construction;

/// <summary>
///     A node's sprite layers show on the client while the server has it on that node, and hide once it moves on.
/// </summary>
[TestOf(typeof(KsConstructionNodeLayersComponent))]
public sealed class KsConstructionNodeLayersTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: constructionGraph
  id: KsTestNodeLayersGraph
  start: closed
  graph:
  - node: closed
  - node: open
  - node: passing # moves straight on to open, as taking an organ out goes back to the open chest
    actions:
    - !type:SetNode
      node: open
  - node: leaving # the same, to closed
    actions:
    - !type:SetNode
      node: closed

- type: entity
  id: KsTestNodeLayersThing
  components:
  - type: Sprite
    layers:
    - sprite: /Textures/_KS14/Mobs/Surgery/open_body.rsi
      state: ribcage_open
      map: [ ks-test-open ]
      visible: false
  - type: Construction
    graph: KsTestNodeLayersGraph
    node: closed
  - type: KsConstructionNodeLayers
    layers:
      open:
      - ks-test-open

- type: entity
  parent: KsTestNodeLayersThing
  id: KsTestNodeLayersPassingThing
  components:
  - type: Construction
    graph: KsTestNodeLayersGraph
    node: passing
";

    private const string Thing = "KsTestNodeLayersThing";
    private const string PassingThing = "KsTestNodeLayersPassingThing";
    private const string Layer = "ks-test-open";

    [Test]
    public async Task ALayerShowsOnlyOnItsNode()
    {
        await SpawnTarget(Thing);
        Assert.That(LayerVisible(), Is.False, "the layer should start hidden");

        await SetNode("open");
        Assert.That(LayerVisible(), Is.True, "the layer should show on its node");

        await SetNode("closed");
        Assert.That(LayerVisible(), Is.False, "the layer should hide off its node");
    }

    /// <summary>
    ///     A node whose actions move on to another leaves what shows on that other one, not on the node passed through.
    /// </summary>
    [Test]
    public async Task ANodePassedThroughLeavesTheLayersOfTheNextOne()
    {
        await SpawnTarget(Thing);

        await SetNode("passing");
        Assert.That(LayerVisible(), Is.True, "the layer should show once moved on to its node");

        await SetNode("passing");
        Assert.That(LayerVisible(), Is.True, "the layer should stay when passing through back to its node");

        await SetNode("leaving");
        Assert.That(LayerVisible(), Is.False, "the layer should hide once moved on to another node");
    }

    /// <summary>
    ///     The same for something that starts on such a node.
    /// </summary>
    [Test]
    public async Task StartingOnANodePassedThroughShowsTheNextOne()
    {
        await SpawnTarget(PassingThing);
        await RunTicks(5);
        Assert.That(LayerVisible(), Is.True, "the layer should show once moved on to its node");
    }

    private async Task SetNode(string node)
    {
        await Server.WaitPost(() => SConstruction.ChangeNode(STarget!.Value, null, node, true, null));
        await RunTicks(5);
    }

    private bool LayerVisible()
    {
        var spriteSystem = CEntMan.System<SpriteSystem>();
        var spriteComponent = CEntMan.GetComponent<SpriteComponent>(CTarget!.Value);
        Assert.That(spriteSystem.LayerMapTryGet((CTarget.Value, spriteComponent), Layer, out var index, false), Is.True);
        return spriteComponent[index].Visible;
    }
}
