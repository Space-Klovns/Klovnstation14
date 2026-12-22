using System.Numerics;
using Content.Shared._KS14.Examine;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Examine;
using Content.Shared.Pinpointer;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Map;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     The beacon locator's shared side: the networked list of live beacons, picking the nearest of them, and the
///         mode switch (a verb, predicted) that says which beacons count. The server keeps the list and the
///         pinpointer's target; the client drives the arrow from the list.
/// </summary>
public abstract partial class KsSharedRaidPinpointerSystem : EntitySystem
{
    [Dependency] protected SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    private static readonly LocId ModeVerbMessage = "ks-raid-pinpointer-verb-mode";
    private static readonly LocId ModeSetMessage = "ks-raid-pinpointer-mode-set";
    private static readonly LocId ModeExamineMessage = "ks-raid-pinpointer-mode-examine";

    /// <summary>
    ///     The beacon of this kind counts in <paramref name="mode"/>.
    /// </summary>
    public static bool Matches(KsRaidPinpointerMode mode, bool reliable)
    {
        return mode == KsRaidPinpointerMode.Any || reliable;
    }

    /// <summary>
    ///     Switches what the locator looks for, and has it look again at once. Does nothing if it already is.
    /// </summary>
    /// <param name="userUid">
    ///     Told of it, in a popup, when given.
    /// </param>
    public void SetMode(Entity<KsRaidPinpointerComponent> locator, KsRaidPinpointerMode mode, EntityUid? userUid = null)
    {
        if (locator.Comp.Mode == mode)
            return;

        locator.Comp.Mode = mode;
        locator.Comp.NextRetarget = TimeSpan.Zero;
        Dirty(locator);

        if (userUid is { } user)
            _popupSystem.PopupEntity(KsPopupMessage.Create(ModeSetMessage, ("mode", mode)), locator, user);
    }

    /// <summary>
    ///     The other mode: the verb's, and what it would switch to.
    /// </summary>
    private static KsRaidPinpointerMode Other(KsRaidPinpointerMode mode)
    {
        return mode == KsRaidPinpointerMode.Reliable ? KsRaidPinpointerMode.Any : KsRaidPinpointerMode.Reliable;
    }

    /// <summary>
    ///     Only whoever carries it: a locator no one carries holds the prototype's mode on every other client, not the
    ///         one it was set to, so its verb and its examine line would be a guess.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetAlternativeVerbs(Entity<KsRaidPinpointerComponent> entity, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess || !IsCarriedBy(entity.Owner, args.User))
            return;

        var userUid = args.User;
        var nextMode = Other(entity.Comp.Mode);
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(ModeVerbMessage, ("mode", nextMode)),
            Priority = 2,
            Act = () => SetMode(entity, nextMode, userUid),
        });
    }

    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsRaidPinpointerComponent> entity, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange || !IsCarriedBy(entity.Owner, args.Examiner))
            return;

        using (args.PushKsGroup(nameof(KsRaidPinpointerComponent), KsExaminePriority.State))
        {
            args.PushMarkup(Loc.GetString(ModeExamineMessage, ("mode", entity.Comp.Mode)));
        }
    }

    /// <summary>
    ///     The locator is on <paramref name="carrierUid"/>: in a hand, a slot or a bag they carry.
    /// </summary>
    protected bool IsCarriedBy(EntityUid locatorUid, EntityUid carrierUid)
    {
        return locatorUid != carrierUid && _transformSystem.ContainsEntity(carrierUid, locatorUid);
    }

    /// <summary>
    ///     Networks where the live beacons are, if that changed.
    /// </summary>
    protected void SetLiveBeacons(Entity<KsRaidPinpointerComponent> locator, List<KsRaidLiveBeacon> liveBeacons)
    {
        if (locator.Comp.LiveBeacons.Count == liveBeacons.Count && !locator.Comp.LiveBeacons.Exists(beacon => !liveBeacons.Contains(beacon)))
            return;

        locator.Comp.LiveBeacons = new List<KsRaidLiveBeacon>(liveBeacons);
        Dirty(locator);
    }

    /// <summary>
    ///     The way from <paramref name="position"/> to the nearest live beacon on <paramref name="mapId"/> that the
    ///         locator's mode counts, if there is one.
    /// </summary>
    protected static bool TryGetNearestBeacon(KsRaidPinpointerComponent locatorComponent, MapId mapId, Vector2 position, out Vector2 direction)
    {
        direction = default;
        var nearestDistance = float.MaxValue;
        foreach (var beacon in locatorComponent.LiveBeacons)
        {
            if (beacon.Coordinates.MapId != mapId || !Matches(locatorComponent.Mode, beacon.Reliable))
                continue;

            var offset = beacon.Coordinates.Position - position;
            var distance = offset.LengthSquared();
            if (distance >= nearestDistance)
                continue;

            nearestDistance = distance;
            direction = offset;
        }

        return nearestDistance < float.MaxValue;
    }

    /// <summary>
    ///     How far off the target is, by the pinpointer's own bands, as the server's pinpointer reckons it.
    /// </summary>
    protected static Distance GetDistance(PinpointerComponent pinpointerComponent, Vector2 direction)
    {
        var distance = direction.Length();
        if (distance <= pinpointerComponent.ReachedDistance)
            return Distance.Reached;

        if (distance <= pinpointerComponent.CloseDistance)
            return Distance.Close;

        return distance <= pinpointerComponent.MediumDistance ? Distance.Medium : Distance.Far;
    }
}
