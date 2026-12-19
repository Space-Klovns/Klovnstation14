namespace Content.Shared.Storage.EntitySystems;

public abstract partial class SharedStorageSystem
{
    /// <summary>
    /// Plays the storage "rustle" animation (a quick squash-and-stretch of the storage's sprite) if the storage
    /// has <see cref="StorageComponent.Animated"/> enabled. Predicted for <paramref name="user"/> and networked
    /// to everyone else in PVS range.
    /// </summary>
    protected void AnimateStorage(Entity<StorageComponent> storage, EntityUid? user = null)
    {
        if (!storage.Comp.Animated)
            return;

        PlayStorageAnimation(storage, user);
    }

    /// <summary>
    /// Plays a clientside storage rustle animation for the specified uid.
    /// </summary>
    protected abstract void PlayStorageAnimation(EntityUid uid, EntityUid? user);
}
