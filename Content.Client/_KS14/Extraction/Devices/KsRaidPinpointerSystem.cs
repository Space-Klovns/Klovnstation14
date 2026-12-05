using Content.Client.Pinpointer;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Pinpointer;
using Robust.Client.GameObjects;
using Robust.Client.Player;

namespace Content.Client._KS14.Extraction.Devices;

/// <summary>
///     Turns a switched-on beacon locator's arrow on this client, from the networked live beacons and where this client
///         sees the locator, every tick: carried about, it follows the nearest beacon at once rather than a round trip
///         and a retarget later. Runs before upstream's pinpointer, which draws the arrow from what this sets; a server
///         state puts the server's arrow back for a moment, and the next tick turns it again before it is drawn.
///         Switching it on is still the server's (upstream's toggle is not predicted). Only a locator the local player
///         carries: no other is sent the beacons.
/// </summary>
public sealed partial class KsRaidPinpointerSystem : SharedKsRaidPinpointerSystem
{
    [Dependency] private PinpointerSystem _pinpointerSystem = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private AppearanceSystem _appearanceSystem = default!;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesBefore.Add(typeof(PinpointerSystem));
    }

    /// <summary>
    ///     A handful of locators, and only switched-on ones go further: the arrow follows the locator's own movement,
    ///         which raises nothing to drive it by.
    /// </summary>
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_playerManager.LocalEntity is not { } localUid)
            return;

        var query = EntityQueryEnumerator<KsRaidPinpointerComponent, PinpointerComponent, TransformComponent>();
        while (query.MoveNext(out var locatorUid, out var locatorComponent, out var pinpointerComponent, out var transformComponent))
        {
            // The beacons are sent only to the one carrying it; a locator put down keeps the list it had, gone stale.
            if (!pinpointerComponent.IsActive || !IsCarriedBy(locatorUid, localUid))
                continue;

            // No beacon in this client's list: it may not have been sent yet, so the server's arrow stays as it is,
            // rather than "unknown" over the top of it. Where there truly is none, the server's says so too.
            var position = _transformSystem.GetWorldPosition(transformComponent);
            if (!TryGetNearestBeacon(locatorComponent, transformComponent.MapID, position, out var direction))
                continue;

            _pinpointerSystem.TrySetArrowAngle((locatorUid, pinpointerComponent), direction.ToWorldAngle());
            var distance = GetDistance(pinpointerComponent, direction);
            _pinpointerSystem.SetDistance((locatorUid, pinpointerComponent), distance);
            _appearanceSystem.SetData(locatorUid, PinpointerVisuals.TargetDistance, distance);
        }
    }
}
