using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.DoAfter;
using Content.Shared.Wires;

namespace Content.IntegrationTests.Tests.Construction.Interaction;

public sealed class PanelScrewing : InteractionTest
{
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

        // KS14 start: the screwdriver is instant (ToolComponent.KsInstant), so there is no DoAfter to interrupt. Each use
        //   toggles the panel straight away instead.
        /*
        // Interrupted DoAfters
        await InteractUsing(Screw, awaitDoAfters: false);
        await CancelDoAfters();
        Assert.That(comp.Open, Is.False);
        await InteractUsing(Screw);
        Assert.That(comp.Open, Is.True);
        await InteractUsing(Screw, awaitDoAfters: false);
        await CancelDoAfters();
        Assert.That(comp.Open, Is.True);
        await InteractUsing(Screw);
        Assert.That(comp.Open, Is.False);
        */
        await InteractUsing(Screw, awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(comp.Open, Is.True);
        await InteractUsing(Screw, awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(comp.Open, Is.False);
        // KS14 end
    }
}

