using Content.Shared.Procedural;
using Content.Shared.Whitelist;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Cuts a cored dungeon into areas by its preset's <c>ksBelt</c> and <c>ksSectors</c>, and puts gate rooms in some
///         of its <c>ksGates</c> slots: belt gates from the outer ring into the belt, bulkhead gates between
///         neighbouring sectors. Records them in <c>Dungeon.KsSectors</c>. Runs after <see cref="KsCoreDunGen"/>, whose
///         reading of the preset's turn it needs; does nothing for a preset without a belt.
/// </summary>
public sealed partial class KsSectorDunGen : IDunGenLayer
{
    /// <summary>
    ///     Gate rooms, by the tags of their connector rooms' <c>dungeonRoom</c>; only those whose two doors are on
    ///         opposite sides are used.
    /// </summary>
    [DataField(required: true)]
    public EntityWhitelist GateRooms = new();

    [DataField]
    public int MinBeltGates = 2;

    [DataField]
    public int MaxBeltGates = 3;

    /// <summary>
    ///     Per bulkhead.
    /// </summary>
    [DataField]
    public int MinBulkheadGates = 1;

    /// <summary>
    ///     Per bulkhead.
    /// </summary>
    [DataField]
    public int MaxBulkheadGates = 2;

    /// <summary>
    ///     A belt gate is at least this far round the core's centre from every core connector's outer door.
    /// </summary>
    [DataField]
    public Angle MinConnectorAngle = Angle.FromDegrees(35);

    /// <summary>
    ///     Belt gates are at least this far round the core's centre from each other.
    /// </summary>
    [DataField]
    public Angle MinBeltGateAngle = Angle.FromDegrees(60);
}
