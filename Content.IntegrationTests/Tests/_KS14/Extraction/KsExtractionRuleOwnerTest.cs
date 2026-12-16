#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.GameTicking;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Whoever spawns while an extraction rule is running is given their body as their own, so their next body can't
///         take back what this one carried.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionRuleSystem))]
public sealed class KsExtractionRuleOwnerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.RuleId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.OwnerMobId;

    private async Task<EntityUid> SpawnPlayerBody()
    {
        EntityUid body = default;
        await Server.WaitPost(() =>
        {
            body = SEntMan.Spawn(_mob);
            SEntMan.EventBus.RaiseEvent(EventSource.Local,
                new PlayerSpawnCompleteEvent(body, ServerSession!, null, lateJoin: true, silent: true, 0, EntityUid.Invalid, new HumanoidCharacterProfile()));
        });

        return body;
    }

    [Test]
    public async Task BodiesSpawnedWhileTheRuleRunsAreOwned()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var ownedBody = await SpawnPlayerBody();

        await Server.WaitPost(() => Server.System<GameTicker>().EndGameRule(ruleUid));
        var unownedBody = await SpawnPlayerBody();

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.TryGetComponent(ownedBody, out KsRaidBodyComponent? owned), Is.True, "a body spawned during the rule is owned");
            Assert.That(owned!.UserId, Is.EqualTo(ServerSession!.UserId));
            Assert.That(SEntMan.HasComponent<KsRaidBodyComponent>(unownedBody), Is.False, "a body spawned with no extraction rule running is not");
        });
    }
}
