using System.Collections.Generic;
using System.Linq;
using Robust.Client.GameObjects;
using Robust.Shared.Maths;
using Content.IntegrationTests.Tests.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;

namespace Content.IntegrationTests.Tests._KS14.Construction;

/// <summary>
///     The atmospheric shield generator is a thin machine, so taking it apart must leave a frame with the same
///         footprint instead of the full-tile standard machine frame, and building from that frame yields the generator.
/// </summary>
public sealed class KsAtmosShieldGenFrameTest : InteractionTest
{
    private const string Generator = "KsAtmosShieldGen";
    private const string Frame = "KsAtmosShieldGenFrame";
    private const string Board = "KsAtmosShieldGenCircuitboard";
    private const string Manipulator = "MicroManipulatorStockPart";

    [Test]
    public async Task DeconstructingLeavesFrameWithGeneratorFixtures()
    {
        await SpawnTarget(Generator);
        var generatorFixtures = GetFixtures();

        await InteractUsing(Screw);
        await InteractUsing(Pry);

        AssertPrototype(Frame);
        Assert.That(GetFixtures(), Is.EquivalentTo(generatorFixtures),
            "the frame must keep the generator's hitbox and collision layers");
    }

    [Test]
    public async Task BuildingFromFrameYieldsGenerator()
    {
        await SpawnTarget(Frame);

        await InteractUsing(Board);
        await InteractUsing(Steel, 3);
        await InteractUsing(Manipulator);
        await InteractUsing(Screw);

        AssertPrototype(Generator);
    }

    [Test]
    public async Task FrameDrawsOnlyItsOwnSprite()
    {
        await SpawnTarget(Frame);
        await RunTicks(5);

        var frameEntity = CTarget!.Value;
        var spriteSystem = CEntMan.System<SpriteSystem>();
        var sprite = CEntMan.GetComponent<SpriteComponent>(frameEntity);

        string[] LayerStates() => sprite.AllLayers.Where(layer => layer.Visible)
            .Select(layer => layer.RsiState.Name ?? "").ToArray();

        Assert.That(LayerStates(), Is.EqualTo(new[] { "frame" }), "an empty frame shows only its frame layer");

        await InteractUsing(Board);
        await RunTicks(5);

        Assert.That(LayerStates(), Is.EqualTo(new[] { "frame", "box_2" }),
            "inserting a board shows the board layer and no standard box layer");
        Assert.That(sprite.BaseRSI!.Path.ToString(), Does.Contain("shield_gen_frame.rsi"));
    }

    private List<(string Id, Box2 Bounds, int Layer, int Mask)> GetFixtures()
    {
        var result = new List<(string, Box2, int, int)>();
        var fixturesComponent = SEntMan.GetComponent<FixturesComponent>(SEntMan.GetEntity(Target!.Value));

        foreach (var (id, fixture) in fixturesComponent.Fixtures)
        {
            result.Add((id, fixture.Shape.ComputeAABB(Robust.Shared.Physics.Transform.Empty, 0), fixture.CollisionLayer, fixture.CollisionMask));
        }

        return result;
    }
}
