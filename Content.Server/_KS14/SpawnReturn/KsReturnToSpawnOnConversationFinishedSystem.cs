using Content.Server._KS14.McqDialogue;

namespace Content.Server._KS14.SpawnReturn;

/// <inheritdoc cref="KsReturnToSpawnOnConversationFinishedComponent"/>
public sealed partial class KsReturnToSpawnOnConversationFinishedSystem : EntitySystem
{
    [Dependency] private KsSpawnReturnSystem _spawnReturnSystem = default!;

    // The conversation is finished from a dialogue's UI message, so the user can be moved at once.
    [SubscribeLocalEvent]
    private void OnConversationFinished(
        Entity<KsReturnToSpawnOnConversationFinishedComponent> entity,
        ref KsConversationFinishedEvent args)
    {
        _spawnReturnSystem.TryReturn(args.User, out _);
    }
}
