using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

[Serializable, NetSerializable]
public enum KsProcgenHostedEditorAction : byte { Refresh, Stage, Cancel, Operate, ObserveGas }

[Serializable, NetSerializable]
public enum KsProcgenHostedEditorPhase : byte { Idle, Queued, Checking, Cancelling, Staged, Cancelled, Failed, Operating, Operated }

[Serializable, NetSerializable]
public sealed class KsProcgenHostedEditorRequest : EuiMessageBase
{
    public Guid ViewId;
    public Guid OperationId;
    public int ExpectedRevision;
    public KsProcgenHostedEditorAction Action;
    public string BlobId = string.Empty;
    public int Seed;
    public NetEntity? Actor;
    public NetEntity? PowerSource;
}

[Serializable, NetSerializable]
public sealed record KsProcgenHostedEditorArea(string Id, int Cells, int Entrances);

[Serializable, NetSerializable]
public sealed record KsProcgenHostedEditorAttempt(int Ordinal, string? Issue, int Allocations);

[Serializable, NetSerializable]
public sealed record KsProcgenHostedEditorReport(string Fingerprint, string Configuration, int Rooms, int Ports,
    int GasCells, int? ElectricalNetworks, int? LitCells, int? ActorNetworks, string? AccessIssue, string? GasIssue,
    string? ElectricalIssue, string? LightingIssue, string? ActorOutcome);

[Serializable, NetSerializable]
public sealed record KsProcgenHostedEditorPowerReport(string Fingerprint, int Samples, int Loads, int LoadsMet,
    int SourceBackedLoads, KsProcgenHostedEditorLightingReport? Lighting = null, KsProcgenHostedEditorDoorReport[]? Doors = null,
    KsProcgenHostedEditorGasReport? Gas = null);

[Serializable, NetSerializable]
public sealed record KsProcgenHostedEditorGasReport(int RequiredTicks, int ObservedTicks, int Cycles, string? Issue,
    string? Fingerprint = null, KsProcgenAtmosphereDomainObservation[]? Domains = null);

[Serializable, NetSerializable]
public sealed record KsProcgenHostedEditorDoorReport(int X, int Y, int Ticks, string? Issue, string? PortId);

[Serializable, NetSerializable]
public sealed record KsProcgenHostedEditorLightingReport(int SampledCells, int LitCells, int Rooms, int RoomsMeetingTarget,
    int PoweredFixtures, int EmittingPoweredFixtures, string? Issue, KsProcgenRoomLightCoverage[] RoomCoverage,
    int Samples, int SamplesMeetingTargets);

[Serializable, NetSerializable]
public sealed class KsProcgenHostedEditorState : EuiStateBase
{
    public Guid ViewId;
    public Guid AcknowledgedOperation;
    public int Revision;
    public string HostKey = string.Empty;
    public bool AreaListTruncated;
    public KsProcgenHostedEditorPhase Phase;
    public string? Issue;
    public KsProcgenHostedEditorArea[] Areas = [];
    public KsProcgenHostedEditorAttempt[] Attempts = [];
    public KsProcgenHostedEditorReport? Report;
    public KsProcgenHostedEditorPowerReport? PowerReport;
    public KsProcgenHostedEditorGasReport? GasReport;
}
