using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.NPC.Queries.Considerations;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Queries.Considerations;
using Content.Server.NPC.Queries.Curves;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// The preferred-target consideration is added to upstream's target queries by a partial, which must keep their
/// own considerations and only disfavour, never rule out, another candidate.
/// </summary>
public sealed class KsFloodTargetQueryPartialTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    // Instance fields: the kind is server-only, and the linter validates static ones against both sides.
    private readonly ProtoId<UtilityQueryPrototype> _meleeTargets = "NearbyMeleeTargets";
    private readonly ProtoId<UtilityQueryPrototype> _gunTargets = "NearbyGunTargets";

    [Test]
    public void PreferredTargetIsAddedToUpstreamQueries()
    {
        foreach (var queryId in new[] { _meleeTargets, _gunTargets })
        {
            var considerations = SProtoMan.Index(queryId).Considerations;
            var preferred = considerations.OfType<KsPreferredTargetCon>().ToList();

            Assert.That(preferred, Has.Count.EqualTo(1), $"{queryId} gets it once.");
            Assert.That(((BoolCurve)preferred[0].Curve).LowScore, Is.GreaterThan(0f), $"{queryId} must not veto.");
            Assert.That(considerations.OfType<TargetDistanceCon>(), Is.Not.Empty, $"{queryId} keeps upstream's.");
            Assert.That(considerations.OfType<TargetAccessibleCon>(), Is.Not.Empty, $"{queryId} keeps upstream's.");
        }
    }
}
