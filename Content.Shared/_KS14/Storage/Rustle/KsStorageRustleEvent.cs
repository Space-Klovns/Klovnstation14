using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Storage.Rustle;

/// <summary>
///     Tells a client that <see cref="Storage"/> rustled, for those who did not predict it themselves.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsStorageRustleEvent(NetEntity storage) : EntityEventArgs
{
    public readonly NetEntity Storage = storage;
}
