using System.Numerics;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Plumbing.LiquidPump;

/// <summary>
///     A pump placed on a geyser that draws its solution into a buffer offered to the plumbing network.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class KsLiquidPumpComponent : Component
{
    /// <summary>
    ///     Buffer solution that the duct network pulls from.
    /// </summary>
    [DataField(required: true), ViewVariables(VVAccess.ReadOnly)]
    public string BufferSolutionName = "buffer";

    /// <summary>
    ///     How much reagent moves geyser -> buffer, per second.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public FixedPoint2 TransferRate = FixedPoint2.New(100);

    /// <summary>
    ///     FixedPoint2 rounding remainder carried between updates.
    /// </summary>
    [DataField(serverOnly: true), ViewVariables(VVAccess.ReadOnly)]
    public float RemainingToTransfer;

    /// <summary>
    ///     The sprite layer offset for this pipe layer variant, before the geyser lift.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public Vector2 LayerOffset;

    /// <summary>
    ///     Extra upward sprite offset applied only while the pump is anchored on its geyser.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public Vector2 GeyserOffset = new(0, 0.5f);

    /// <summary>
    ///     The geyser this pump is anchored onto, if any. Server-only attachment state.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? GeyserUid;
}

[Serializable, NetSerializable]
public enum KsLiquidPumpVisuals : byte
{
    OnGeyser
}
