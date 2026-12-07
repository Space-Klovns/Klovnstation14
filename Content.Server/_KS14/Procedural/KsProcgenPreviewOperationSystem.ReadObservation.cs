using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

internal readonly record struct KsProcgenReadObservation(Guid Observer, ulong Version);

public sealed partial class KsProcgenPreviewOperationSystem
{
    private const int MaximumReadDepth = 64;
    private int _activeReadCount;
    private KsProcgenReadObservation _rootReadObservation;
    private Guid _readObserver;
    private ulong _structuralVersion;
    private bool _readObserverReady;
    private bool _structuralOverflow;
    private string _lastStructureKind = string.Empty;
    private EntityUid _lastStructureEntity;

    private void InitializeReadObservation()
    {
        _activeReadCount = 0; _rootReadObservation = default;
        _readObserver = Guid.NewGuid(); _structuralVersion = 0; _structuralOverflow = false;
        EntityManager.EntityDeleted += OnObservedEntityDeleted;
        EntityManager.ComponentAdded += OnObservedComponentAdded;
        EntityManager.ComponentRemoved += OnObservedComponentRemoved;
        _readObserverReady = true;
    }

    private void ShutdownReadObservation()
    {
        _readObserverReady = false; _activeReadCount = 0; _rootReadObservation = default;
        EntityManager.EntityDeleted -= OnObservedEntityDeleted;
        EntityManager.ComponentAdded -= OnObservedComponentAdded;
        EntityManager.ComponentRemoved -= OnObservedComponentRemoved;
    }

    // Constant work only. Never throw, inspect components, enforce a budget or delete in events.
    private void ObserveStructure(string kind, EntityUid uid)
    {
        if (!_readObserverReady) return;
        if (_structuralVersion == ulong.MaxValue) _structuralOverflow = true;
        else _structuralVersion++;
        _lastStructureKind = kind; _lastStructureEntity = uid;
    }

    private void OnObservedEntityDeleted(Entity<MetaDataComponent> entity) => ObserveStructure("EntityDeleted", entity.Owner);
    private void OnObservedComponentAdded(AddedComponentEventArgs args) => ObserveStructure("ComponentAdded", args.BaseArgs.Owner);
    private void OnObservedComponentRemoved(RemovedComponentEventArgs args) => ObserveStructure("ComponentRemoved", args.BaseArgs.Owner);

    internal sealed class ReadLease(KsProcgenPreviewOperationSystem owner, KsProcgenReadObservation observation) : IDisposable
    {
        private bool _disposed;
        internal KsProcgenReadObservation Observation { get; } = observation;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // A late scope from a previous observer lifetime cannot release a newer read.
            if (owner._readObserverReady && owner._readObserver == Observation.Observer && owner._activeReadCount > 0)
            {
                owner._activeReadCount--;
                if (owner._activeReadCount == 0) owner._rootReadObservation = default;
            }
        }
    }

    internal bool TryEnterRead(out ReadLease? lease, out KsProcgenIssue? issue)
    {
        lease = null;
        issue = new("PrototypeReadObservationUnavailable", "A live native structure observer is required for read-only capture.");
        // A nested read cannot establish a fresh clean baseline after its parent observed a mutation.
        if (_activeReadCount != 0 && !CheckObservedRead(_rootReadObservation, out issue)) return false;
        if (!TryObserveRead(out var observation)) return false;
        if (_activeReadCount >= MaximumReadDepth)
        { issue = new("PrototypeReadObservationDepthBudget", "Read-only capture nesting exceeds its bounded depth."); return false; }
        if (_activeReadCount == 0) _rootReadObservation = observation;
        _activeReadCount++;
        lease = new(this, observation); issue = null; return true;
    }

    /// <summary>Stop cooperative read work after an observed structural mutation; never call from native events.</summary>
    internal void ReadCheckpoint()
    {
        if (_activeReadCount != 0 && !CheckObservedRead(_rootReadObservation, out var issue))
            throw new KsProcgenCapturedPrototypeException(issue!.Code, detail: issue.Message);
    }

    internal bool TryObserveRead(out KsProcgenReadObservation observation)
    {
        observation = new(_readObserver, _structuralVersion);
        return _readObserverReady && !_structuralOverflow;
    }

    internal bool CheckObservedRead(KsProcgenReadObservation observation, out KsProcgenIssue? issue)
    {
        issue = null;
        if (!_readObserverReady || _structuralOverflow || observation.Observer != _readObserver)
        { issue = new("PrototypeReadObservationUnavailable", "The native structure observer is unavailable or changed during capture."); return false; }
        if (observation.Version == _structuralVersion) return true;
        issue = new("PrototypeReadObservedWorldMutation",
            $"Read-only prototype work observed {_lastStructureKind} on entity {_lastStructureEntity}. " +
            "No rollback or ownership of the affected world entity is implied.");
        return false;
    }
}
