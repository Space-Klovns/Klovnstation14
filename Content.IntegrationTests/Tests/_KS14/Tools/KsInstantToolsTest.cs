#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Doors.Components;
using Content.Shared.Prying.Components;
using Content.Shared.Prying.Systems;
using Content.Shared.Tools;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wires;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Tools;

/// <summary>
///     Instant tools: screwdrivers and the power drill finish every use at once; crowbars, jaws and the fire axe pry floors
///         and anything but a powered airlock at once; and a long tool use has its operating sound. The changes to the
///         upstream tools are partials (<c>_KS14/Entities/Objects/Tools/Partials/</c>).
/// </summary>
public sealed class KsInstantToolsTest : InteractionTest
{
    private const string Drill = "PowerDrill";
    private const string Jaws = "JawsOfLife";
    private const string FireAxe = "FireAxe";
    private const string SyndicateJaws = "SyndicateJawsOfLife";
    private const string Apc = "APCBasic";
    private const string Anchorable = "KsInstantToolsTestAnchorable";
    private const string LoudTool = "KsInstantToolsTestLoudTool";
    private const string OperatingSound = "/Audio/Effects/saw.ogg";
    private static readonly ProtoId<ToolQualityPrototype> AnchoringQuality = "Anchoring";
    private static readonly ProtoId<ToolQualityPrototype> ScrewingQuality = "Screwing";
    private static readonly ProtoId<ToolQualityPrototype> PryingQuality = "Prying";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {Anchorable}
  components:
  - type: Transform
    anchored: false
  - type: Physics
    bodyType: Static
  - type: Anchorable

- type: entity
  parent: BaseItem
  id: {LoudTool}
  components:
  - type: Tool
    qualities:
    - Screwing
    ksOperatingSound:
      path: {OperatingSound}
";

    /// <summary>
    ///     Each partial applied, and the prototype kept upstream's data: a partial that stopped applying, or that replaced
    ///         the prototype, would otherwise look the same.
    /// </summary>
    [Test]
    public async Task PartialsKeepUpstreamData()
    {
        await Server.WaitAssertion(() =>
        {
            var screwdriver = ProtoComp<ToolComponent>(Screw);
            Assert.That(screwdriver.KsInstant, Is.True);
            Assert.That(screwdriver.Qualities, Does.Contain(ScrewingQuality));
            Assert.That(screwdriver.UseSound, Is.Not.Null);

            Assert.That(ProtoComp<ToolComponent>(Drill).KsInstant, Is.True);
            Assert.That(ProtoHasComp<MultipleToolComponent>(Drill), Is.True, "the drill is still upstream's multiple tool");

            var crowbarTool = ProtoComp<ToolComponent>(Pry);
            Assert.That(crowbarTool.KsOperatingSound, Is.Not.Null);
            Assert.That(crowbarTool.UseSound, Is.Not.Null);
            Assert.That(crowbarTool.Qualities, Does.Contain(PryingQuality));
            Assert.That(ProtoComp<ToolTileCompatibleComponent>(Pry).Delay, Is.EqualTo(TimeSpan.Zero));
            var crowbarPrying = ProtoComp<PryingComponent>(Pry);
            Assert.That(crowbarPrying.KsInstantUnpowered, Is.True);
            Assert.That(crowbarPrying.KsCanHoldDoors, Is.True);

            Assert.That(ProtoComp<ToolTileCompatibleComponent>(Jaws).Delay, Is.EqualTo(TimeSpan.Zero));
            var jawsPrying = ProtoComp<PryingComponent>(Jaws);
            Assert.That(jawsPrying.KsInstantUnpowered, Is.True);
            Assert.That(jawsPrying.KsCanHoldDoors, Is.True);
            Assert.That(jawsPrying.PryPowered, Is.True, "upstream's jaws pry powered doors");

            var syndicateJawsPrying = ProtoComp<PryingComponent>(SyndicateJaws);
            Assert.That(syndicateJawsPrying.KsInstantUnpowered, Is.True, "inherited from the jaws");
            Assert.That(syndicateJawsPrying.Force, Is.True, "upstream's syndicate jaws force doors");

            Assert.That(ProtoComp<ToolTileCompatibleComponent>(FireAxe).Delay, Is.EqualTo(TimeSpan.Zero));
            var fireAxePrying = ProtoComp<PryingComponent>(FireAxe);
            Assert.That(fireAxePrying.KsInstantUnpowered, Is.True);
            Assert.That(fireAxePrying.KsCanHoldDoors, Is.False);
            Assert.That(ProtoHasComp<MeleeWeaponComponent>(FireAxe), Is.True, "the fire axe is still upstream's weapon");
        });
    }

    [TestCase(Drill)]
    [TestCase(Screw)]
    public async Task ScrewsAtOnce(string tool)
    {
        await SpawnTarget(Airlock);
        Assert.That(Comp<WiresPanelComponent>().Open, Is.False);

        await InteractUsing(tool, awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty, $"The {tool} started a do-after.");
        Assert.That(Comp<WiresPanelComponent>().Open, Is.True, $"The {tool} did not open the panel at once.");
    }

    [Test]
    public async Task WrenchStillTakesTime()
    {
        await SpawnTarget(Anchorable);
        await InteractUsing(Wrench, awaitDoAfters: false);

        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1), "A plain wrench became instant.");
        AssertAnchored(false);
    }

    [Test]
    public async Task DrillAnchorsAtOnce()
    {
        await SpawnTarget(Anchorable);
        var drill = await PlaceInHands(Drill);

        // Switch the drill from screwing to its bolt bit.
        await Server.WaitPost(() =>
        {
            var toolSystem = SEntMan.System<SharedToolSystem>();
            var uid = ToServer(drill);
            while (!toolSystem.HasQuality(uid, AnchoringQuality))
            {
                toolSystem.CycleMultipleTool(uid);
            }
        });

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Empty, "The drill started a do-after.");
        AssertAnchored();

        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Empty, "The drill started a do-after.");
        AssertAnchored(false);
    }

    [TestCase(Pry)]
    [TestCase(FireAxe)]
    public async Task PriesUnpoweredAirlockAtOnce(string tool)
    {
        await SpawnTarget(Airlock);
        Assert.That(Comp<AirlockComponent>().Powered, Is.False);

        await InteractUsing(tool, awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty, $"The {tool} started a do-after.");
        Assert.That(Comp<DoorComponent>().State, Is.AnyOf(DoorState.Opening, DoorState.Open));
    }

    [TestCase(Pry)]
    [TestCase(Jaws)]
    [TestCase(FireAxe)]
    public async Task PriesFloorAtOnce(string tool)
    {
        await SetTile(Floor);
        await InteractUsing(tool, awaitDoAfters: false);

        Assert.That(ActiveDoAfters, Is.Empty, $"The {tool} started a do-after.");
        await AssertTile(Plating);
    }

    [Test]
    public async Task JawsStillTakeTimeOnPoweredAirlock()
    {
        await SpawnTarget(Airlock);
        await SpawnEntity(Apc, SEntMan.GetCoordinates(TargetCoords));
        await RunTicks(1);
        Assert.That(Comp<AirlockComponent>().Powered, Is.True);

        await InteractUsing(Jaws, awaitDoAfters: false);

        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1), "Jaws pried a powered airlock at once.");
        Assert.That(Comp<DoorComponent>().State, Is.EqualTo(DoorState.Closed));
    }

    /// <summary>
    ///     <see cref="ToolComponent.KsOperatingSound"/> plays as a use of at least
    ///         <see cref="SharedToolSystem.KsOperatingSoundMinimumDelay"/> starts, and not for a shorter one.
    /// </summary>
    [TestCase(0d, true)]
    [TestCase(-0.1d, false)]
    public async Task OperatingSoundPlaysOnlyForLongUses(double offsetSeconds, bool expected)
    {
        var tool = await PlaceInHands(LoudTool);
        var delay = SharedToolSystem.KsOperatingSoundMinimumDelay + TimeSpan.FromSeconds(offsetSeconds);

        await Server.WaitAssertion(() =>
        {
            var toolSystem = SEntMan.System<SharedToolSystem>();
            // Any serialisable do-after event does: nothing waits for this one to finish.
            toolSystem.UseTool(ToServer(tool), SPlayer, null, delay, new[] { ScrewingQuality }, new DoorPryDoAfterEvent(), out var doAfterId);
            Assert.That(doAfterId, Is.Not.Null, "The use did not start.");

            var played = SEntMan.AllEntities<AudioComponent>().Any(audio => audio.Comp.FileName == OperatingSound);
            Assert.That(played, Is.EqualTo(expected), $"Operating sound for a use taking {delay.TotalSeconds} s.");
        });
    }

    private T ProtoComp<T>(EntProtoId id) where T : IComponent, new()
    {
        Assert.That(ProtoMan.Index(id).TryComp(out T? component, Factory), Is.True, $"{id} should have a {typeof(T).Name}");
        return component!;
    }

    private bool ProtoHasComp<T>(EntProtoId id) where T : IComponent, new()
    {
        return ProtoMan.Index(id).HasComp<T>(Factory);
    }
}
