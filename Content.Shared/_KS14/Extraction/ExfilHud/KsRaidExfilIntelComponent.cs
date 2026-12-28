using System.Numerics;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction.ExfilHud;

/// <summary>
///     On the body of a player in a raid: what that player knows of the raid's extraction points, for their exfil panel.
///         Every point on the map has a numbered row, but only the points the player has come near say what they are
///         and whether they can be used; the rest are unknown to them. Sent to the player in the body alone
///         (<see cref="SendOnlyToOwner"/>): what one contractor has found is no one else's to read. Added, kept up to
///         date and removed by the server as the player enters and leaves a raid map; nothing here is saved.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(KsSharedRaidExfilIntelSystem))]
public sealed partial class KsRaidExfilIntelComponent : Component
{
    public override bool SendOnlyToOwner => true;

    /// <summary>
    ///     A row for every exit on the player's map, in the order they are numbered.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<KsRaidExfilEntry> Entries = new();

    /// <summary>
    ///     The raid map these entries are of. Server only: a player who moves to another map starts knowing nothing.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? MapUid;

    /// <summary>
    ///     The points on <see cref="MapUid"/> the player has come near. Server only: it is what is behind the entries,
    ///         and never sent.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public HashSet<EntityUid> Discovered = new();
}

/// <summary>
///     What a player may use an extraction point for, as far as they know.
/// </summary>
[Serializable, NetSerializable]
public enum KsRaidExfilStatus : byte
{
    /// <summary>
    ///     Not found yet: neither what it is nor whether it works.
    /// </summary>
    Unknown,

    /// <summary>
    ///     Open, and asks nothing of whoever uses it.
    /// </summary>
    Available,

    /// <summary>
    ///     Open, and what it asks (a toll, power, a crate) is met: this player could use it now.
    /// </summary>
    Ready,

    /// <summary>
    ///     Open, but asks something that isn't met: it would turn this player away.
    /// </summary>
    Conditional,

    /// <summary>
    ///     Not open: its raid is closing, or it has been used up.
    /// </summary>
    Closed,
}

/// <summary>
///     One row of the exfil panel: an extraction point, or several that are one exit, such as a room of escape pods.
/// </summary>
/// <param name="Number">
///     Which exit it is, counting from one. The panel writes it as <c>EXFIL01</c>.
/// </param>
/// <param name="Point">
///     What kind of point it is (of several, the one the exit goes by), null until <see cref="KsRaidExfilStatus.Unknown"/> is no longer true. The panel reads
///         its name off the prototype.
/// </param>
/// <param name="Position">
///     Where it is on the raid map, null for as long as <paramref name="Point"/> is: where the exits not found yet are is
///         for the player to find out. Points are anchored to a grid that is pinned, so this doesn't change.
/// </param>
/// <param name="Condition">
///     What it asks, while it is <see cref="KsRaidExfilStatus.Conditional"/>: of several points, the one that status is from.
/// </param>
[Serializable, NetSerializable]
public readonly record struct KsRaidExfilEntry(int Number, EntProtoId? Point, KsRaidExfilStatus Status, Vector2? Position, LocId? Condition = null);
