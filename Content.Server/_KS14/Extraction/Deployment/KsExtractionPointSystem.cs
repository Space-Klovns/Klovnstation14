using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     Takes whoever holds on to an extraction point long enough out of the raid, to a return point, while the raid
///         it stands in is open.
/// </summary>
public sealed partial class KsExtractionPointSystem : EntitySystem
{
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;
    [Dependency] private SharedDoAfterSystem _doAfterSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    private const string DeadMessage = "ks-extraction-beacon-dead";
    private const string ChargingMessage = "ks-extraction-beacon-charging";
    private const string ExamineMessage = "ks-extraction-beacon-examine";

    [SubscribeLocalEvent]
    private void OnActivate(Entity<KsExtractionPointComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        args.Handled = true;

        if (!IsLive(entity))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create(DeadMessage), entity, args.User, PopupType.SmallCaution);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, args.User, entity.Comp.ExtractDelay, new KsRaidExtractDoAfterEvent(), entity, target: entity)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = false,
            DistanceThreshold = 1.5f,
        };

        if (_doAfterSystem.TryStartDoAfter(doAfter))
            _popupSystem.PopupEntity(KsPopupMessage.Create(ChargingMessage, ("user", args.User)), entity, PopupType.Medium);
    }

    [SubscribeLocalEvent]
    private void OnExtractDoAfter(Entity<KsExtractionPointComponent> entity, ref KsRaidExtractDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;

        // The raid may have ended while the point locked on.
        if (!TryExtract(args.User, entity))
            _popupSystem.PopupEntity(KsPopupMessage.Create(DeadMessage), entity, args.User, PopupType.SmallCaution);
    }

    /// <summary>
    ///     Takes the mob to a return point, if the extraction point stands in the open raid. False, and the mob stays,
    ///         otherwise, or when there is no return point or the mob can't be moved.
    /// </summary>
    public bool TryExtract(EntityUid mobUid, EntityUid pointUid)
    {
        if (Transform(pointUid).MapUid is not { } mapUid
            || !_ruleSystem.IsActiveRaidMap(mapUid)
            || !_ruleSystem.TryGetRule(mapUid, out var rule)
            || !_ruleSystem.TryPickReturnPoint(out var destination)
            || !_travelSystem.TryTravel(mobUid, destination))
            return false;

        var ev = new KsRaidExtractedEvent(rule.Owner, mobUid);
        RaiseLocalEvent(ref ev);
        return true;
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsExtractionPointComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(ExamineMessage, ("live", IsLive(entity))));
    }

    private bool IsLive(EntityUid pointUid)
    {
        return Transform(pointUid).MapUid is { } mapUid && _ruleSystem.IsActiveRaidMap(mapUid);
    }
}
