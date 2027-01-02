using Content.Shared._KS14.Hallucinations;
using Robust.Client.Player;

namespace Content.Client._KS14.Hallucinations;

/// <summary>
///     Receives what this player alone is to perceive, hands it to the kind's own system, and deletes what was
///         spawned for it once the player leaves.
/// </summary>
public sealed partial class KsPrivateHallucinationSystem : EntitySystem
{
    [Dependency] private IPlayerManager _playerManager = default!;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
    }

    [SubscribeNetworkEvent]
    private void OnHallucination(KsPrivateHallucinationEvent message)
    {
        if (_playerManager.LocalEntity is null || !ProtoMan.TryIndex(message.Id, out var hallucination))
            return;

        hallucination.Kind.RaisePlayEvent(EntityManager, message);
    }

    /// <summary>
    ///     Marks an entity of this client's own, to be deleted when <paramref name="playerUid"/> leaves its map or
    ///         the client leaves that body for none.
    /// </summary>
    public void Track(EntityUid uid, EntityUid playerUid)
    {
        EnsureComp<KsPrivateHallucinationComponent>(uid).MapUid = Transform(playerUid).MapUid;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var playerMapUid = _playerManager.LocalEntity is { } playerUid ? Transform(playerUid).MapUid : null;

        // Paused ones too: the map that was left may be paused.
        var query = AllEntityQuery<KsPrivateHallucinationComponent>();
        while (query.MoveNext(out var uid, out var hallucinationComponent))
        {
            if (playerMapUid is null || hallucinationComponent.MapUid != playerMapUid)
                QueueDel(uid);
        }
    }
}
