using Content.Shared._KS14.Examine;
using Content.Shared.Examine;

namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     Tells the player a token can be cashed in on the spot: the examine line. The redeeming is the server's
///         (<c>KsRaidTokenRedeemSystem</c>).
/// </summary>
public sealed partial class KsRaidTokenRedeemExamineSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidTokenRedeemComponent> entity, ref ExaminedEvent args)
    {
        using (args.PushKsGroup(nameof(KsRaidTokenRedeemComponent), KsExaminePriority.Property))
        {
            args.PushMarkup(Loc.GetString("ks-extraction-token-redeem-examine",
                ("percent", (int) MathF.Round(entity.Comp.Fraction * 100f))));
        }
    }
}
