using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;

namespace Content.Server._KS14.Extraction.Deployment;

/// <summary>
///     The server's side of the extraction point: keeps each point's networked liveness up to date, and takes whoever
///         holds on to one long enough out of the raid, to a return point, while the raid it stands in is open.
/// </summary>
public sealed partial class KsExtractionPointSystem : SharedKsExtractionPointSystem
{
    [Dependency] private KsExtractionRuleSystem _ruleSystem = default!;
    [Dependency] private KsRaidTravelSystem _travelSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        // The rule and generation change phase in their updates: syncing after them, the points say so the same tick.
        UpdatesAfter.Add(typeof(KsExtractionRuleSystem));
        UpdatesAfter.Add(typeof(KsRaidGenerationSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // A few points a raid; liveness is only dirtied when it changes.
        var query = EntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out var point, out var xform))
        {
            SetLive((pointUid, point), xform.MapUid is { } mapUid && _ruleSystem.IsActiveRaidMap(mapUid));
        }
    }

    protected override void Extract(Entity<KsExtractionPointComponent> point, EntityUid userUid)
    {
        if (!TryExtract(userUid, point))
            Refuse(point, userUid);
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
}
