using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.Scoring;

[Serializable, NetSerializable]
public enum KsRaidSellPointUiKey : byte
{
    Key,
}

/// <summary>
///     The player asks the hatch to buy these items (rows they picked). Only which items: the server decides what is
///         sellable and what it pays, and drops whatever the sender doesn't carry.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsRaidSellPointSellMessage(List<NetEntity> items) : BoundUserInterfaceMessage
{
    public readonly List<NetEntity> Items = items;
}
