#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.EntityTable;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Security;

/// <summary>
///     The head of security's locker holds a telescopic shield, added to the upstream fill by a partial, and keeps what
///         upstream put in it. A partial that stopped applying looks exactly like the unmodified prototype.
/// </summary>
[TestFixture]
public sealed class KsHeadOfSecurityLockerTest : GameTest
{
    private static readonly ProtoId<EntityTablePrototype> HeadOfSecurityLocker = "LockerFillHeadOfSecurityNoHardsuit";
    private static readonly EntProtoId TelescopicShield = "TelescopicShield";
    private static readonly EntProtoId UpstreamLockerItem = "WeaponDisabler";

    [Test]
    public async Task LockerHoldsTheTelescopicShield()
    {
        await Server.WaitAssertion(() =>
        {
            var spawns = Server.System<EntityTableSystem>().GetSpawns(SProtoMan.Index(HeadOfSecurityLocker)).ToList();
            Assert.That(spawns, Does.Contain(TelescopicShield));
            Assert.That(spawns, Does.Contain(UpstreamLockerItem), "Upstream's locker items must be kept.");
        });
    }
}
