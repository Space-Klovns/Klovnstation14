using Content.Shared.Standing;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;

namespace Content.Shared._KS14.Sleep;

/// <summary>
///     Someone falling asleep on their feet falls with a thud everyone hears, themselves included. A knockdown plays the
///         fall predicted, leaving out the one falling, who then misses it whenever the sleep wasn't predicted on their
///         client (gas, chems, a faint mid-surgery). So they go down quietly, on both sides, and the server alone plays
///         the fall to everyone around: once each.
/// </summary>
public sealed partial class KsSleepFallSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;

    [Dependency] private EntityQuery<StandingStateComponent> _standingQuery = default!;

    /// <summary>
    ///     Lays <paramref name="uid"/> down as they fall asleep, if they are standing, with the fall heard by all.
    /// </summary>
    public void FallAsleep(EntityUid uid)
    {
        if (!_standingQuery.TryComp(uid, out var standingComponent) ||
            _standingStateSystem.IsDown((uid, standingComponent)) ||
            !_standingStateSystem.Down(uid, playSound: false, dropHeldItems: false, standingState: standingComponent) ||
            !_standingStateSystem.IsDown((uid, standingComponent)) ||
            !_netManager.IsServer)
        {
            return;
        }

        _audioSystem.PlayPvs(standingComponent.DownSound, uid);
    }
}
