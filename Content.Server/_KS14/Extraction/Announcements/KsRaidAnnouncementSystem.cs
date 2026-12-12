using Content.Server._KS14.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.PopupLocalization;

namespace Content.Server._KS14.Extraction.Announcements;

/// <summary>
///     The raid facility's public address: announcements to everyone on a raid map whose rule has a
///         <see cref="KsRaidAnnouncerComponent"/>, as its sender. Other areas call <see cref="Announce"/>; the power
///         lines are this system's own, as the plant's power changes by a contractor's hand.
/// </summary>
public sealed partial class KsRaidAnnouncementSystem : EntitySystem
{
    [Dependency] private KsAnnouncementSystem _announcementSystem = default!;
    [Dependency] private EntityQuery<KsRaidMapComponent> _raidMapQuery = default!;
    [Dependency] private EntityQuery<KsRaidAnnouncerComponent> _announcerQuery = default!;

    private static readonly LocId PowerLostMessage = "ks-extraction-announce-power-lost";
    private static readonly LocId PowerRestoredMessage = "ks-extraction-announce-power-restored";

    /// <summary>
    ///     Says <paramref name="message"/> to everyone on the raid map. False, with nothing said, if its rule makes no
    ///         announcements.
    /// </summary>
    public bool Announce(EntityUid raidMapUid, KsPopupMessage message)
    {
        if (!_raidMapQuery.TryComp(raidMapUid, out var raidMapComponent)
            || !_announcerQuery.TryComp(raidMapComponent.RuleUid, out var announcerComponent))
            return false;

        announcerComponent.Styles.TryGetValue(message.Id, out var style);
        _announcementSystem.AnnounceOnMap(
            raidMapUid,
            announcerComponent.Sender,
            message,
            style?.Sound ?? announcerComponent.Sound,
            style?.Color ?? announcerComponent.Color,
            style?.Volume);
        return true;
    }

    /// <summary>
    ///     The power going down or coming back by someone's hand at the plant. The raid opening says nothing, and a remote
    ///         switch is announced by whoever made it (the response).
    /// </summary>
    [SubscribeLocalEvent]
    private void OnRaidPowerChanged(ref KsRaidPowerChangedEvent args)
    {
        NotePlantDown(ref args); // KS14: districts that follow the plant down are not announced one by one
        if (args.Cause != KsRaidPowerChangeCause.Plant)
            return;

        Announce(args.RaidMapUid, KsPopupMessage.Create(args.Powered ? PowerRestoredMessage : PowerLostMessage));
    }
}
