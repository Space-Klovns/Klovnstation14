using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.DoAfter;
using Content.Shared.Wires;

namespace Content.IntegrationTests.Tests.Construction.Interaction;

public sealed class PanelScrewing : InteractionTest
{
    // KS14 start: the screwdriver is instant (ToolComponent.SpeedModifier 0), so the interrupted do-afters use a slow copy
    private const string KsSlowScrew = "KsPanelScrewingSlowScrewdriver";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: {Screw}
  id: {KsSlowScrew}
  components:
  - type: Tool
    speedModifier: 1
";
    // KS14 end

    // Test wires panel on both airlocks & tcomms servers. These both use the same component, but comms may have
    // conflicting interactions due to encryption key removal interactions.
    [Test]
    [TestCase("Airlock")]
    [TestCase("TelecomServerFilled")]
    public async Task WiresPanelScrewing(string prototype)
    {
        await SpawnTarget(prototype);
        var comp = Comp<WiresPanelComponent>();

        // Open & close panel
        Assert.That(comp.Open, Is.False);
        await InteractUsing(Screw);
        Assert.That(comp.Open, Is.True);
        await InteractUsing(Screw);
        Assert.That(comp.Open, Is.False);

        // Interrupted DoAfters
        await InteractUsing(KsSlowScrew /* KS14: was Screw */, awaitDoAfters: false);
        await CancelDoAfters();
        Assert.That(comp.Open, Is.False);
        await InteractUsing(KsSlowScrew /* KS14: was Screw */);
        Assert.That(comp.Open, Is.True);
        await InteractUsing(KsSlowScrew /* KS14: was Screw */, awaitDoAfters: false);
        await CancelDoAfters();
        Assert.That(comp.Open, Is.True);
        await InteractUsing(KsSlowScrew /* KS14: was Screw */);
        Assert.That(comp.Open, Is.False);
    }
}

