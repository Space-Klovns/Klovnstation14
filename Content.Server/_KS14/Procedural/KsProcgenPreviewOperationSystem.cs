namespace Content.Server._KS14.Procedural;

/// <summary>Prevents capture/preview callbacks from nesting an owned allocation transaction.</summary>
public sealed partial class KsProcgenPreviewOperationSystem : EntitySystem
{
    public const int MaximumAllocationsPerStage = 256;
    private object? _owner;
    private List<EntityUid>? _allocations;
    private KsProcgenSourceWorkLedger? _sourceWork;

    public bool Active => _owner != null || _activeReadCount != 0;
    public int CapturedEntityCount => _allocations?.Count ?? 0;

    internal bool IsCapturing(List<EntityUid> allocations) =>
        _owner != null && ReferenceEquals(_allocations, allocations);

    public override void Initialize()
    {
        base.Initialize();
        EntityManager.EntityAdded += OnEntityAdded;
        InitializeReadObservation();
    }

    public override void Shutdown()
    {
        ShutdownReadObservation();
        EntityManager.EntityAdded -= OnEntityAdded;
        _allocations = null; _sourceWork = null; _owner = null;
        base.Shutdown();
    }

    // Allocation precedes components and transforms. Only record here: never inspect, delete,
    // initialize or throw to enforce a budget inside this event. Callers check at safe boundaries.
    private void OnEntityAdded(Entity<MetaDataComponent> entity)
    {
        ObserveStructure("EntityAdded", entity.Owner);
        _allocations?.Add(entity.Owner);
        _sourceWork?.ObserveAllocation();
    }

    internal void SetSourceWork(object owner, KsProcgenSourceWorkLedger? sourceWork)
    {
        if (!ReferenceEquals(_owner, owner)) throw new InvalidOperationException("Only the active operation may attach native work accounting.");
        _sourceWork = sourceWork;
    }

    internal bool TryEnter(object owner)
    {
        if (Active)
            return false;
        _owner = owner;
        _allocations = null; _sourceWork = null;
        return true;
    }

    internal void SetCapture(object owner, List<EntityUid>? allocations)
    {
        if (!ReferenceEquals(_owner, owner)) throw new InvalidOperationException("Only the active preview operation may change allocation capture.");
        _allocations = allocations;
    }

    internal void Exit(object owner)
    {
        if (ReferenceEquals(_owner, owner))
        {
            _allocations = null; _sourceWork = null;
            _owner = null;
        }
    }
}
