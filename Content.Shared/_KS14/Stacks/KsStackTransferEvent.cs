namespace Content.Shared._KS14.Stacks;

/// <summary>
///     Raised on the receiving stack when units are about to move into it from another stack, before either count
///         changes.
/// </summary>
[ByRefEvent]
public readonly record struct KsStackTransferEvent(EntityUid Donor, EntityUid Recipient, int Amount);

/// <summary>
///     Asks the receiving stack whether units may move into it from another stack. Pure: raised any number of times,
///         handlers change only <see cref="Cancelled"/>.
/// </summary>
[ByRefEvent]
public record struct KsCanMergeStacksEvent(EntityUid Donor, EntityUid Recipient)
{
    public bool Cancelled;
}
