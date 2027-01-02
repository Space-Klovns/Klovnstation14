using Content.Server._KS14.McqDialogue;

namespace Content.Server._KS14.SpawnReturn;

/// <summary>
///     Returns a user to where they would spawn once they have seen this entity's
///         <see cref="KsConversationComponent"/> through.
/// </summary>
[RegisterComponent]
public sealed partial class KsReturnToSpawnOnConversationFinishedComponent : Component;
