using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural;

/// <summary>A complete native light sample of one requested room.</summary>
[Serializable, NetSerializable]
public sealed record KsProcgenRoomLightCoverage(string RoomId, int FloorCells, int LitCells, int RequiredLitCells)
{
    public bool MeetsTarget => LitCells >= RequiredLitCells;
    public int MissingLitCells => Math.Max(0, RequiredLitCells - LitCells);
}
