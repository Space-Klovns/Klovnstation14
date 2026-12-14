#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Construction.Conditions;
using Content.Server.Construction.Components;
using Content.Server.Gravity;
using Content.Shared.Gravity;
using Content.Shared.Standing;
using Content.Shared.Stunnable;

namespace Content.IntegrationTests.Tests._KS14.Construction;

/// <summary>
///     Surgery doesn't start on someone standing: a scalpel cuts them open only once they lie down.
/// </summary>
[TestOf(typeof(KsLyingDown))]
public sealed class KsLyingDownTest : InteractionTest
{
    private const string Patient = "MobHuman";
    private const string Scalpel = "Scalpel";
    private const string StartNode = "start";
    private const string IncisionNode = "OpenIncision";

    private string Node => SEntMan.GetComponent<ConstructionComponent>(STarget!.Value).Node;

    [Test]
    public async Task ScalpelNeedsThePatientDown()
    {
        await SpawnTarget(Patient);
        Assert.That(Node, Is.EqualTo(StartNode));

        await InteractUsing(Scalpel);
        Assert.That(Node, Is.EqualTo(StartNode), "Someone standing must not be cut open.");

        await Server.WaitPost(() =>
        {
            // Nobody is knocked down while weightless.
            var gravity = SEntMan.EnsureComponent<GravityComponent>(MapData.Grid);
            SEntMan.System<GravitySystem>().EnableGravity(MapData.Grid, gravity);
            SEntMan.System<SharedStunSystem>().TryKnockdown(STarget!.Value, TimeSpan.FromSeconds(60), drop: false);
        });
        await RunTicks(5);
        Assert.That(SEntMan.System<StandingStateSystem>().IsDown(STarget!.Value), "This test needs the patient down.");

        await InteractUsing(Scalpel);
        Assert.That(Node, Is.EqualTo(IncisionNode), "Someone lying down must be cut open.");
    }
}
