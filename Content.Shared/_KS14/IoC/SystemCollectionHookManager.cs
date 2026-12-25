using Robust.Shared.Network;

namespace Content.Shared._KS14.IoC;

/// <summary>
///     Tells classes outside the entity systems when <see cref="IEntitySystemManager.DependencyCollection"/> is ready, and
///         hands it to them. That collection, used to inject into a class, resolves <see cref="EntityQuery{TComp}"/> and
///         <see cref="EntitySystem"/>, unlike the <see cref="IDependencyCollection"/> used by the default
///         <see cref="IoCManager"/>. It is public on the engine, but throws until the systems have initialised.
/// </summary>
public sealed partial class SystemCollectionHookManager
{
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    private readonly ISawmill _sawmill = default!;

    public SystemCollectionHookManager()
    {
        _sawmill = Logger.GetSawmill("sys.collectionhook.man");
    }

    /// <summary>
    ///     Dependency collection that contains all loaded systems and component queries,
    ///         unlike that of <see cref="IoCManager"/>.
    /// </summary>
    [Access(Other = AccessPermissions.ReadExecute)]
    public IDependencyCollection DependencyCollection => _entitySystemManager.DependencyCollection;
    private Action<IDependencyCollection>? _onSystemCollectionAvailable = null;

    private bool _initalisedCollection = false;

    // Fuuckk
    private bool IsProperlyInitialised()
    {
        try
        {
            var get = DependencyCollection;
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        return true;
    }

    public void TryInit()
    {
        if (!_initalisedCollection)
        {
            _sawmill.Info($"Collectionsysman initialised on {(_netManager.IsServer ? "server" : "client")}");
            _initalisedCollection = true;
        }

        // Not only the first time. A client that reconnects initialises its systems again, before the collection is back,
        //      so they hook in here again, and returning early left every one of them waiting for good. Cleared, so
        //      that nothing is called twice.
        var hooked = _onSystemCollectionAvailable;
        _onSystemCollectionAvailable = null;
        hooked?.Invoke(DependencyCollection);
    }

    public void Reset()
    {
        _sawmill.Info($"Collectionsysman reset on {(_netManager.IsServer ? "server" : "client")}");
        _initalisedCollection = false;
        _onSystemCollectionAvailable = null;
    }

    /// <summary>
    ///     Hooks an action to be called when the full <see cref="IDependencyCollection"/>
    ///         is available, calling it immediately if the collection
    ///         is already available.
    /// </summary>
    public void HookAction(Action act)
    {
        if (IsProperlyInitialised())
        {
            act();
            return;
        }

        _onSystemCollectionAvailable += (_) => act();
    }

    /// <inheritdoc cref="HookAction(Action)"/>
    /// <param name="act">Is given <see cref="SystemCollectionHookManager.DependencyCollection"/>: a dependency collection that already contains all loaded systems and component queries.</param>
    public void HookAction(Action<IDependencyCollection> act)
    {
        if (IsProperlyInitialised())
        {
            act(DependencyCollection);
            return;
        }

        _onSystemCollectionAvailable += act;
    }
}
