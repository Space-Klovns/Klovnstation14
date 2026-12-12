using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Power;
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

    private static readonly LocId DistrictPowerLostMessage = "ks-extraction-announce-district-power-lost";
    private static readonly LocId DistrictPowerRestoredMessage = "ks-extraction-announce-district-power-restored";

    /// <summary>
    ///     Only by someone's hand in the district. The core has its own announcements, the raid opening says nothing, and
    ///         a switch from afar is announced by whoever made it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnDistrictPowerChanged(ref KsRaidDistrictPowerChangedEvent args)
    {
        if (args.Cause != KsRaidPowerChangeCause.Plant
            || args.District == KsRaidDistricts.Core
            || !_announcerQuery.TryComp(args.RuleUid, out var announcerComponent))
            return;

        var key = (args.District, args.Powered);
        if (announcerComponent.DistrictNextAnnounce.TryGetValue(key, out var nextAnnounce) && _gameTiming.CurTime < nextAnnounce)
            return;

        announcerComponent.DistrictNextAnnounce[key] = _gameTiming.CurTime + announcerComponent.DistrictCooldown;
        Announce(
            args.RaidMapUid,
            KsPopupMessage.Create(
                args.Powered ? DistrictPowerRestoredMessage : DistrictPowerLostMessage,
                ("district", KsRaidDistricts.GetLocaleKey(args.District))));
    }
}
