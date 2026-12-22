using Content.Shared._KS14.Storage.Rustle;
using Robust.Shared.Player;

namespace Content.Server._KS14.Storage.Rustle;

public sealed class KsStorageRustleSystem : KsSharedStorageRustleSystem
{
    protected override void Play(EntityUid storage, EntityUid? user)
    {
        // The user's own client has played it already, as it predicted the act
        var viewers = Filter.Pvs(storage).RemoveWhereAttachedEntity(attached => attached == user);
        RaiseNetworkEvent(new KsStorageRustleEvent(GetNetEntity(storage)), viewers);
    }
}
