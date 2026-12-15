using System.Collections.Generic;
using System.Linq;
using Content.Shared.Construction.Components;
using Content.Shared.Construction.Prototypes;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Maths;
using Content.IntegrationTests.Tests.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;

namespace Content.IntegrationTests.Tests._KS14.Construction;

/// <summary>
///     The atmospheric shield generator is a thin machine, so taking it apart must leave a frame with the same
///         footprint instead of the full-tile standard machine frame, and building from that frame yields the generator.
/// </summary>
[TestOf(typeof(Content.Server.Construction.ConstructionSystem))]
public sealed class KsAtmosShieldGenFrameTest : InteractionTest
{
    private static readonly EntProtoId Generator = "KsAtmosShieldGen";
    private static readonly EntProtoId Frame = "KsAtmosShieldGenFrame";
    private static readonly EntProtoId Board = "KsAtmosShieldGenCircuitboard";
    private static readonly ProtoId<ConstructionPrototype> FrameRecipe = "KsAtmosShieldGenFrame";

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

    [TestCase(90f)]
    [TestCase(180f)]
    [TestCase(270f)]
    public async Task DeconstructingKeepsRotation(float degrees)
    {
        await SpawnTarget(Generator);
        await Server.WaitPost(() =>
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(STarget!.Value, Angle.FromDegrees(degrees)));

        await InteractUsing(Screw);
        await InteractUsing(Pry);

        AssertPrototype(Frame);
        await Server.WaitAssertion(() =>
        {
            var rotation = SEntMan.GetComponent<TransformComponent>(STarget!.Value).LocalRotation;
            Assert.That(rotation.Degrees, Is.EqualTo(degrees).Within(0.1), "the frame turned away from the generator it came from");
        });
    }

    [Test]
    public async Task BuildingFromFrameYieldsGenerator()
    {
        await SpawnTarget(Frame);

        // what the board asks for, not a copy of it
        Assert.That(ProtoMan.Index(Board).TryGetComponent<MachineBoardComponent>(out var requirements, Factory),
            "the board has no machine board data");

        await InteractUsing(Board);
        foreach (var (stack, amount) in requirements!.StackRequirements)
            await InteractUsing(ProtoMan.Index(stack).Spawn, amount);
        foreach (var (_, part) in requirements.ComponentRequirements)
            await InteractUsing(part.DefaultPrototype);
        foreach (var (_, part) in requirements.TagRequirements)
            await InteractUsing(part.DefaultPrototype);
        await InteractUsing(Screw);

        AssertPrototype(Generator);
    }

    [Test]
    public async Task FrameCanBeBuiltFromTheConstructionMenu()
    {
        await StartConstruction(FrameRecipe);
        await InteractUsing(Steel, 5);
        await InteractUsing(Cable);

        AssertPrototype(Frame);
    }

    [Test]
    public async Task DestroyingTheFrameDropsItsBoard()
    {
        await SpawnTarget(Frame);
        await InteractUsing(Board);

        await Server.WaitPost(() =>
        {
            var boardContainer = SEntMan.System<SharedContainerSystem>().GetContainer(STarget!.Value, Content.Server.Construction.Components.MachineFrameComponent.BoardContainerName);
            Assert.That(boardContainer.ContainedEntities, Is.Not.Empty, "the board did not go in");
            var damage = new Content.Shared.Damage.DamageSpecifier();
            damage.DamageDict["Blunt"] = 150;
            SEntMan.System<Content.Shared.Damage.Systems.DamageableSystem>().TryChangeDamage(STarget.Value, damage, ignoreResistances: true);
        });
        await RunTicks(5);

        // The frame also drops its steel; only the board is under test.
        await AssertEntityLookup((Board, 1), failOnExcess: false);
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
