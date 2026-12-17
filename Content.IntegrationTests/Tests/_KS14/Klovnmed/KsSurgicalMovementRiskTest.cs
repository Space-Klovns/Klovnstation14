#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Klovnmed.SurgicalMovementRisk;
using Content.Server.Construction;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Klovnmed;

/// <summary>
///     Walking about with an incision open makes it bleed; with the ribcage open, the same check knocks the patient out.
///         Lying down, nothing happens.
/// </summary>
[TestOf(typeof(KsSurgicalMovementRiskSystem))]
public sealed class KsSurgicalMovementRiskTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: MobHuman
  id: KsTestSurgicalMovementPatient
  components:
  - type: KsSurgicalMovementRisk
    interval: 0.1
    minSpeed: 0
    risks:
      OpenIncision:
        chance: 1
        bleed: 1
      Saw open ribcage:
        chance: 1
        bleed: 1
        unconscious: 5
";

    private const string Patient = "KsTestSurgicalMovementPatient";

    [Test]
    public async Task WalkingWithAnOpenIncisionBleeds()
    {
        await SpawnTarget(Patient);
        await SetNode("OpenIncision");

        Assert.That(Bleed(), Is.GreaterThan(0f), "walking with the incision open should make it bleed");
        Assert.That(Unconscious(), Is.False, "an incision alone shouldn't knock anyone out");
    }

    [Test]
    public async Task WalkingWithTheRibcageOpenKnocksThemOut()
    {
        await SpawnTarget(Patient);
        await SetNode("Saw open ribcage");

        Assert.That(Unconscious(), Is.True, "walking with the ribcage open should knock them out");
    }

    [Test]
    public async Task LyingDownIsSafe()
    {
        await SpawnTarget(Patient);
        await Server.WaitPost(() =>
            SEntMan.System<StandingStateSystem>().Down(STarget!.Value, playSound: false, dropHeldItems: false, force: true));
        await SetNode("Saw open ribcage");

        Assert.Multiple(() =>
        {
            Assert.That(Bleed(), Is.Zero, "lying down shouldn't tear anything");
            Assert.That(Unconscious(), Is.False);
        });
    }

    private async Task SetNode(string node)
    {
        await Server.WaitPost(() => SEntMan.System<ConstructionSystem>().ChangeNode(STarget!.Value, null, node, false, null));
        await RunTicks(30);
    }

    private float Bleed()
    {
        return SEntMan.GetComponent<BloodstreamComponent>(STarget!.Value).BleedAmount;
    }

    private bool Unconscious()
    {
        return SEntMan.System<StatusEffectsSystem>().HasStatusEffect(STarget!.Value, SleepingSystem.StatusEffectForcedSleeping);
    }
}
