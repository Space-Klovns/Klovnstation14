using System.Numerics;
using Content.Shared._KS14.PredictedSpawning;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._KS14.PredictedSpawning;

/// <summary>
///     This client's own copy of a user-mode spawn (see <see cref="KsSharedPredictedSpawnSystem"/>), kept for its
///         whole life rather than deleted on the next state reset. Client-only, on a client-only entity.
/// </summary>
[RegisterComponent, Access(typeof(KsPredictedSpawnSystem))]
public sealed partial class KsKeptPredictedSpawnComponent : Component
{
    /// <summary>
    ///     Whether <see cref="SimulatedPosition"/> and the fields beside it hold a step's result yet.
    /// </summary>
    [ViewVariables]
    public bool HasSimulatedTransform;

    /// <summary>
    ///     Where the last first-time-predicted physics step left the entity, before the transform lerp wrote its
    ///         interpolated, rendered position over it.
    /// </summary>
    [ViewVariables]
    public Vector2 SimulatedPosition;

    /// <inheritdoc cref="SimulatedPosition"/>
    [ViewVariables]
    public Angle SimulatedRotation;

    /// <summary>
    ///     The parent <see cref="SimulatedPosition"/> is relative to.
    /// </summary>
    [ViewVariables]
    public EntityUid SimulatedParent;

    /// <summary>
    ///     Where that step's lerp starts from. The lerp only ever puts the entity between this and
    ///         <see cref="SimulatedPosition"/>, so anywhere else means something else moved it.
    /// </summary>
    [ViewVariables]
    public Vector2 LerpOrigin;

    /// <summary>
    ///     Whether a deletion asked for while a state was being applied is waiting for the next tick.
    /// </summary>
    /// <seealso cref="KsPredictedSpawnSystem.PredictedQueueDelDeferrable"/>
    [ViewVariables]
    public bool DeletionDeferred;

    /// <summary>
    ///     The server's copy of this spawn, hidden on this client, once it has arrived and been matched to this one.
    ///         This copy is steered towards it, and deleted with it.
    /// </summary>
    [ViewVariables]
    public EntityUid? ServerCopy;

    /// <summary>
    ///     <see cref="ServerCopy"/>'s network id, which still names it once it is deleted: its hit's impact arrives
    ///         after the state that deleted it.
    /// </summary>
    [ViewVariables]
    public NetEntity? ServerCopyNetEntity;

    /// <summary>
    ///     When this copy was spawned. One that is still unmatched long after has no server copy coming (the server
    ///         refused the shot), and is deleted.
    /// </summary>
    [ViewVariables]
    public TimeSpan SpawnTime;

    /// <summary>
    ///     The tick this copy was spawned on, which its server copy carries too
    ///         (<see cref="KsPredictedSpawnComponent.SpawnTick"/>): what matches the two.
    /// </summary>
    [ViewVariables]
    public GameTick SpawnTick;

    /// <inheritdoc cref="KsPredictedSpawnComponent.ShotOrdinal"/>
    [ViewVariables]
    public int ShotOrdinal;

    /// <summary>
    ///     This client's id for the shot, which outlives this copy: the server's hits of the shot arrive after it is
    ///         gone, and what this copy predicted of them (pending damage) is found by it.
    /// </summary>
    [ViewVariables]
    public int ShotId;

    /// <summary>
    ///     The impacts this copy has played: what it hit, and where.
    /// </summary>
    [ViewVariables]
    public List<(EntityUid Target, MapCoordinates Coordinates)> PlayedImpacts = new();

    /// <summary>
    ///     Whether the server's copy played this shot's impact before this one hit anything; this one then plays none.
    /// </summary>
    [ViewVariables]
    public bool ServerImpactPlayed;

    /// <summary>
    ///     The tick this copy was left to the server's on (it was reflected), if it was. It flies on only until the server's
    ///         copy, once released, takes its place: it hits nothing, and is not steered towards a server copy that has yet to
    ///         get as far. Null again if the server's copy gets well past that point without being released.
    /// </summary>
    /// <seealso cref="KsPredictedSpawnSystem.ReleaseToServer"/>
    [ViewVariables]
    public GameTick? HandedOverTick;
}
