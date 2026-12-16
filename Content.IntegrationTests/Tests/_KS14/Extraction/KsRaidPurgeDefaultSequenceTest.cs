#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Purge;
using NUnit.Framework;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The shipped lead-up: the lights turn red no later than the first stage that sounds a klaxon (the first warning
///         that something is wrong), and the static before the purge stays well under what the purge itself brings.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPurgeSequencePrototype))]
public sealed class KsRaidPurgeDefaultSequenceTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly ProtoId<KsRaidPurgeSequencePrototype> _sequence = "KsRaidPurgeSequenceDefault";

    [Test]
    public async Task LightsTurnRedAtTheFirstWarningAndTheLeadUpStaticIsWeak()
    {
        await Server.WaitAssertion(() =>
        {
            if (!Server.ProtoMan.TryIndex(_sequence, out var sequence))
                Assert.Ignore("the private module is not present");

            var firstWarning = sequence!.Stages.First(stage => stage.Klaxon != null);
            var firstRed = sequence.Stages.First(stage => stage.Lights?.Color != null);
            Assert.That(firstRed.Remaining, Is.GreaterThanOrEqualTo(firstWarning.Remaining),
                "the red takeover begins with the first warning at the latest");

            var peakStatic = sequence.Stages.Max(stage => stage.StaticIntensity);
            Assert.That(peakStatic, Is.LessThanOrEqualTo(sequence.Pulse.PassStaticIntensity / 3f),
                "the static before the purge is at most a third of the static as the purge passes");
        });
    }
}
