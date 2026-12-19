namespace Content.Server._KS14.Chat;

/// <summary>
///     What this entity says, whispers, emotes or sends over the radio is not written to the admin log. For bodies outside
///         the round, such as a deathmatch clone, whose chatter would only bury the round's own logs.
/// </summary>
[RegisterComponent]
public sealed partial class KsNoChatLogsComponent : Component;
