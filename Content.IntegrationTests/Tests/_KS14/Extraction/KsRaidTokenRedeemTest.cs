#nullable enable
using Content.Server.Cargo.Systems;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A scavenger token used in hand pays its share of the fence's price at once, inside a raid, and is spent.
///         The world and the ledger (sell rate, starting scrip) are <see cref="KsRaidSellHatchFixture"/>'s.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidTokenRedeemComponent))]
public sealed class KsRaidTokenRedeemTest : KsRaidSellHatchFixture
{
    private readonly EntProtoId _tokenProto = "KsTestRedeemToken";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsTestRedeemToken
  components:
  - type: StaticPrice
    price: 77
  - type: KsRaidTokenRedeem
";

    [Test]
    public async Task UseInHandPaysShareAndDeletesToken()
    {
        await SetUpWorld();
        EntityUid tokenUid = default;
        var expected = 0;
        await Server.WaitAssertion(() =>
        {
            tokenUid = SSpawnAtPosition(_tokenProto, SellMap.GridCoords);
            StartRaid();

            var fraction = SEntMan.GetComponent<KsRaidTokenRedeemComponent>(tokenUid).Fraction;
            var price = SEntMan.System<PricingSystem>().GetPrice(tokenUid, includeContents: false);
            expected = (int) Math.Floor(price * SellRate * fraction);
            Assert.That(expected, Is.GreaterThan(0), "precondition: the token is worth scrip");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, tokenUid), "precondition: held");

            Assert.That(SEntMan.System<SharedInteractionSystem>().UseInHandInteraction(A1, tokenUid), "the use was not handled");
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expected), "the token did not pay its share");
            Assert.That(SEntMan.Deleted(tokenUid) || SEntMan.IsQueuedForDeletion(tokenUid), "the token was not spent");
        });
    }
}
