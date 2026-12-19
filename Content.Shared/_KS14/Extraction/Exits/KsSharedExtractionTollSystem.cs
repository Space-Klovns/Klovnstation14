using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Examine;

namespace Content.Shared._KS14.Extraction.Exits;

/// <summary>
///     A toll gate turns away whoever can't pay, on both sides: the contractor's balance and the gate's price are
///         networked, so the client predicts the refusal. The server alone takes the scrip, in its own system, once the
///         contractor is through.
/// </summary>
public abstract partial class KsSharedExtractionTollSystem : EntitySystem
{
    [Dependency] protected EntityQuery<KsRaidBodyComponent> _bodyQuery = default!;
    [Dependency] private EntityQuery<CMVendorUserComponent> _vendorUserQuery = default!;
    [Dependency] private IViewVariablesManager _viewVariablesManager = default!;

    public override void Initialize()
    {
        base.Initialize();

        // The VV window writes past [Access]: a write of the price goes through the setter, so the lamp follows.
        _viewVariablesManager.GetTypeHandler<KsExtractionTollComponent>().AddPath(
            nameof(KsExtractionTollComponent.Price),
            (_, tollComponent) => tollComponent.Price,
            (uid, price, tollComponent) =>
            {
                if (tollComponent != null || TryComp(uid, out tollComponent))
                    SetPrice((uid, tollComponent), price);
            });
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _viewVariablesManager.GetTypeHandler<KsExtractionTollComponent>().RemovePath(nameof(KsExtractionTollComponent.Price));
    }

    /// <summary>
    ///     Sets the scrip a ride costs, and tells what shows it (<see cref="KsExtractionTollPriceChangedEvent"/>).
    /// </summary>
    public void SetPrice(Entity<KsExtractionTollComponent> toll, int price)
    {
        price = Math.Max(price, 0);
        if (toll.Comp.Price == price)
            return;

        toll.Comp.Price = price;
        Dirty(toll);

        var ev = new KsExtractionTollPriceChangedEvent();
        RaiseLocalEvent(toll, ref ev);
    }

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
            args.Refuse(KsPopupMessage.Create(entity.Comp.InsufficientMessage, ("price", entity.Comp.Price), ("balance", balance)), entity.Comp.InsufficientSound, KsExtractRefusalRank.Price);
        }
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsExtractionTollComponent> entity, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString(entity.Comp.ExamineMessage, ("price", entity.Comp.Price)));
    }

    /// <summary>
    ///     Whether the contractor's scrip covers the gate's price: never while the gate is shut.
    /// </summary>
    public bool CanPay(Entity<KsExtractionTollComponent> toll, EntityUid bodyUid)
    {
        return toll.Comp.PointsType is { } pointsType && GetBalance(bodyUid, pointsType) >= toll.Comp.Price;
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
    ///     Sets the key of the scrip the gate takes from the ledger's terms, or shuts it when there are none. Server: it
    ///         follows the ledger.
    /// </summary>
    protected void SetLedgerTerms(Entity<KsExtractionTollComponent> toll, KsRaidLedgerTerms terms)
    {
        if (toll.Comp.PointsType == terms.PointsType)
            return;

        toll.Comp.PointsType = terms.PointsType;
        Dirty(toll);
    }
}
