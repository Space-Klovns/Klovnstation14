using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Examine;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     A toll gate turns away whoever can't pay, on both sides: the contractor's balance and the gate's price are
///         networked, so the client predicts the refusal. The server alone takes the scrip, in its own system, once the
///         contractor is through.
/// </summary>
public abstract partial class SharedKsExtractionTollSystem : EntitySystem
{
    [Dependency] protected EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<CMVendorUserComponent> _vendorUserQuery = default!;

    [SubscribeLocalEvent]
    private void OnCanExtract(Entity<KsExtractionTollComponent> entity, ref KsCanExtractEvent args)
    {
        if (entity.Comp.PointsType is not { } pointsType)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.ClosedMessage), entity.Comp.InsufficientSound);
            return;
        }

        if (!_bodyQuery.HasComp(args.User))
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.NotContractorMessage), entity.Comp.InsufficientSound);
            return;
        }

        var balance = GetBalance(args.User, pointsType);
        if (balance < entity.Comp.Price)
        {
            args.Refuse(KsPopupMessage.Create(entity.Comp.InsufficientMessage, ("price", entity.Comp.Price), ("balance", balance)), entity.Comp.InsufficientSound);
        }
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsExtractionTollComponent> entity, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString(entity.Comp.ExamineMessage, ("price", entity.Comp.Price)));
    }

    /// <summary>
    ///     The scrip on the contractor's body under the key; none if it has not been mirrored there.
    /// </summary>
    private int GetBalance(EntityUid bodyUid, string pointsType)
    {
        return _vendorUserQuery.TryComp(bodyUid, out var vendorUserComponent)
            ? vendorUserComponent.ExtraPoints?.GetValueOrDefault(pointsType) ?? 0
            : 0;
    }

    /// <summary>
    ///     Sets the key of the scrip the gate takes, or shuts it with null. Server: it follows the ledger.
    /// </summary>
    protected void SetLedgerTerms(Entity<KsExtractionTollComponent> toll, string? pointsType)
    {
        if (toll.Comp.PointsType == pointsType)
            return;

        toll.Comp.PointsType = pointsType;
        Dirty(toll);
    }
}
