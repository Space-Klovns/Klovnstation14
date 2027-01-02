using Content.Server._KS14.McqDialogue;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;

namespace Content.Server._KS14.SpawnReturn;

/// <inheritdoc cref="KsReturnToSpawnOnConversationFinishedComponent"/>
public sealed partial class KsReturnToSpawnOnConversationFinishedSystem : EntitySystem
{
    [Dependency] private KsSpawnReturnSystem _spawnReturnSystem = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    // The conversation is finished from a dialogue's UI message, so the user can be moved at once.
    [SubscribeLocalEvent]
    private void OnConversationFinished(
        Entity<KsReturnToSpawnOnConversationFinishedComponent> entity,
        ref KsConversationFinishedEvent args)
    {
        // The conversation has ended either way, so they can talk again to try again.
        if (!_spawnReturnSystem.TryReturn(args.User, out _))
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-spawn-return-failed"), args.User, args.User);
    }
}
