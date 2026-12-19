using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Mapping;

/// <summary>
///     Asks the server to save every z-level of the stack the sender's map is in, in one file. It is answered like
///         <see cref="Content.Shared.Mapping.MappingSaveMapMessage"/>, with the file's text.
/// </summary>
public sealed class KsMappingSaveStackMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableUnordered;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
    }
}
