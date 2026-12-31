using Content.Server._KS14.Flood.Hive;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server._KS14.Flood.Forms;

/// <summary>
/// Sets new forms up, and tells whether a player controls one. The AI plays the form of a player who disconnected until
/// they are back.
/// </summary>
public sealed partial class KsFloodFormSystem : KsSharedFloodFormSystem
{
    [Dependency] private KsFloodHiveInfoSystem _hiveInfoSystem = default!;
    [Dependency] private KsFloodLeadershipSystem _leadershipSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private SharedMindSystem _mindSystem = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;

    /// <summary>
    /// Whether the AI plays this body: no player controls it, nor owns it while connected, as a ghost that may return.
    /// </summary>
    public bool IsAutonomous(EntityUid uid)
        => !HasComp<ActorComponent>(uid) &&
           (!_mindSystem.TryGetMind(uid, out _, out var mindComponent) || !IsPlayerConnected(mindComponent));

    private bool IsPlayerConnected(MindComponent mindComponent)
        => _playerManager.TryGetSessionById(mindComponent.UserId, out var session) &&
           session.Status != SessionStatus.Disconnected;

    // MapInit is also raised when the component is added to a body that a player is already in.
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodFormComponent> entity, ref MapInitEvent args)
    {
        _leadershipSystem.SilenceIfRecovering(entity);
        _hiveInfoSystem.Resend(entity.Owner);
    }

    // An NPC's brain stays asleep in a body that has a mind, so it is woken here. The player may have been in a ghost
    //      rather than in the form itself.
    [SubscribeLocalEvent]
    private void OnPlayerDetached(PlayerDetachedEvent args)
    {
        if (args.Player.Status == SessionStatus.Disconnected &&
            TryGetOwnedForm(args.Player, out var formUid) &&
            !_mobStateSystem.IsIncapacitated(formUid))
            _npcSystem.WakeNPC(formUid);
    }

    [SubscribeLocalEvent]
    private void OnPlayerAttached(PlayerAttachedEvent args)
    {
        if (TryGetOwnedForm(args.Player, out var formUid))
            _npcSystem.SleepNPC(formUid);
    }

    private bool TryGetOwnedForm(ICommonSession session, out EntityUid formUid)
    {
        formUid = default;
        if (!_mindSystem.TryGetMind(session.UserId, out _, out var mindComponent) ||
            mindComponent.OwnedEntity is not { } ownedUid ||
            TerminatingOrDeleted(ownedUid) ||
            !HasComp<KsFloodFormComponent>(ownedUid))
            return false;

        formUid = ownedUid;
        return true;
    }
}
