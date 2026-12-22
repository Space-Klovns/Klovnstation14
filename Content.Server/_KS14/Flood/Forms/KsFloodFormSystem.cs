using Content.Server._KS14.Flood.Hive;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Mind;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Forms;

/// <summary>
/// Sets new forms up, and tells whether a player controls one.
/// </summary>
public sealed partial class KsFloodFormSystem : KsSharedFloodFormSystem
{
    [Dependency] private KsFloodHiveInfoSystem _hiveInfoSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;

    /// <summary>
    /// Whether no player controls this body, nor owns it while disconnected.
    /// </summary>
    public bool IsAutonomous(EntityUid uid)
        => !HasComp<ActorComponent>(uid) && !_mindSystem.TryGetMind(uid, out _, out _);

    // MapInit is also raised when the component is added to a body that a player is already in.
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodFormComponent> entity, ref MapInitEvent args)
    {
        _leadershipSystem.SilenceIfRecovering(entity);
        _hiveInfoSystem.Resend(entity.Owner);
    }
}
