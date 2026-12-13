using Content.Shared.Doors.Components;

namespace Content.Shared.Doors.Systems;

public abstract partial class SharedDoorSystem
{
    /// <summary>
    ///     A snapshot of <see cref="_activeDoors"/> for one update, kept so the update allocates nothing: door
    ///         transitions can change the active set while it is being walked.
    /// </summary>
    private readonly List<Entity<DoorComponent>> _doorsToUpdate = new();

    private List<Entity<DoorComponent>> KsSnapshotActiveDoors()
    {
        _doorsToUpdate.Clear();
        _doorsToUpdate.AddRange(_activeDoors);
        return _doorsToUpdate;
    }
}
