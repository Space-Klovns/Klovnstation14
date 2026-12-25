using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// Sent by an overseer's hive panel to replace the directive every member reads.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsFloodDirectiveMessage(string text) : BoundUserInterfaceMessage
{
    /// <summary>
    /// The longest directive the server accepts, in characters.
    /// </summary>
    public const int MaxLength = 160;

    /// <summary>
    /// The directive the player typed.
    /// </summary>
    public string Text = text;
}
