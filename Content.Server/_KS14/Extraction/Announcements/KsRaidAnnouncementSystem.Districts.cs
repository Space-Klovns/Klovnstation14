using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Power.Bus;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Extraction.Announcements;

/// <summary>
///     The quiet announcements of a belt or a sector losing or regaining its power: low priority, so they carry their
///         own soft style (<see cref="KsRaidAnnouncerComponent.Styles"/>) and are held back while the same one was made
///         lately (<see cref="KsRaidAnnouncerComponent.DistrictCooldown"/>).
/// </summary>
public sealed partial class KsRaidAnnouncementSystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsPowerBusSystem _powerBusSystem = default!;
    [Dependency] private EntityQuery<KsRaidPowerGridComponent> _gridQuery = default!;

    private static readonly LocId DistrictPowerLostMessage = "ks-extraction-announce-district-power-lost";
    private static readonly LocId DistrictPowerRestoredMessage = "ks-extraction-announce-district-power-restored";

    /// <summary>
    ///     Only by someone's hand in the district. The core has its own announcements, the raid opening says nothing, and
    ///         a switch from afar is announced by whoever made it. A district that goes down with the plant, or comes
    ///         back from that, is the plant's announcements' to cover (<see cref="KsRaidAnnouncerRaidStateComponent.DistrictsFollowingPlant"/>).
    /// </summary>
    [SubscribeLocalEvent]
    private void OnDistrictPowerChanged(ref KsRaidDistrictPowerChangedEvent args)
    {
        if (args.Cause != KsRaidPowerChangeCause.Plant
            || args.District == KsRaidDistricts.Core
            || !_announcerQuery.TryComp(args.RuleUid, out var announcerComponent)
            || !_raidStateQuery.TryComp(args.RaidMapUid, out var raidStateComponent))
            return;

        if (FollowsPlant(raidStateComponent, args))
            return;

        var key = (args.District, args.Powered);
        if (raidStateComponent.DistrictNextAnnounce.TryGetValue(key, out var nextAnnounce) && _gameTiming.CurTime < nextAnnounce)
            return;

        raidStateComponent.DistrictNextAnnounce[key] = _gameTiming.CurTime + announcerComponent.DistrictCooldown;
        Announce(
            args.RaidMapUid,
            KsPopupMessage.Create(
                args.Powered ? DistrictPowerRestoredMessage : DistrictPowerLostMessage,
                ("district", KsRaidDistricts.GetLocaleKey(args.District))));
    }

    /// <summary>
    ///     The plant going down takes note of every district then live. Those go down with it while it is out, and come
    ///         back (in any order with the core's own return) once, each.
    /// </summary>
    private void NotePlantDown(ref KsRaidPowerChangedEvent args)
    {
        if (args.Powered
            || !_raidStateQuery.TryComp(args.RaidMapUid, out var raidStateComponent)
            || !_gridQuery.TryComp(args.RaidMapUid, out var gridComponent))
            return;

        foreach (var strip in gridComponent.Strips.Values)
        {
            if (strip.District != KsRaidDistricts.Core && _powerBusSystem.IsLive(args.RaidMapUid, strip.Channel))
                raidStateComponent.DistrictsFollowingPlant.Add(strip.District);
        }
    }

    private bool FollowsPlant(KsRaidAnnouncerRaidStateComponent raidStateComponent, KsRaidDistrictPowerChangedEvent args)
    {
        if (!args.Powered)
            return !_powerBusSystem.IsLive(args.RaidMapUid, KsRaidDistricts.GetChannel(KsRaidDistricts.Core));

        return raidStateComponent.DistrictsFollowingPlant.Remove(args.District);
    }
}
