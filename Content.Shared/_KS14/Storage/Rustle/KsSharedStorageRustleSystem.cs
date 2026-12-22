namespace Content.Shared._KS14.Storage.Rustle;

/// <summary>
///     A storage rustles, a quick squash and spring back of its sprite, when it is opened or something goes in or out of it.
///         The client of whoever did it plays it as it predicts the act; everyone else who can see the storage is told.
/// </summary>
public abstract class KsSharedStorageRustleSystem : EntitySystem
{
    /// <summary>
    ///     Rustles <paramref name="storage"/>, unless it is set to keep still.
    /// </summary>
    /// <param name="user">Who opened it or moved something in or out, whose client plays it already. Null for nobody.</param>
    public void Rustle(EntityUid storage, EntityUid? user)
    {
        if (HasComp<KsStorageStillComponent>(storage))
            return;

        Play(storage, user);
    }

    protected abstract void Play(EntityUid storage, EntityUid? user);
}
