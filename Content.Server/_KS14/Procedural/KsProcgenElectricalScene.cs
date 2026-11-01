using Content.Shared._KS14.Procedural;
using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenElectricalSourceBinding(string Id, EntityUid Uid, string PrototypeId,
    Vector2 Position, Angle Rotation, EntityUid ParentUid, bool Anchored, bool? Substation,
    KsProcgenElectricalVoltage? CableVoltage, bool Wall, bool Window, bool Door,
    KsProcgenElectricalPrototypeFact Fact);

internal delegate string? KsProcgenElectricalSceneInspector(int maximumScannedEntities,
    out List<EntityUid> members, out int scannedEntities);

/// <summary>
/// Read-only electrical view of a real retained owner. The inspection delegate audits that owner's
/// complete scene; a procedural portion is never represented by a fake standalone stage.
/// </summary>
internal sealed record KsProcgenElectricalScene(KsProcgenStageHandle Owner, EntityUid GridUid,
    KsProcgenRequestSnapshot Request, KsProcgenOwnedScene Scene, IReadOnlyList<EntityUid> Entities,
    IReadOnlyList<IReadOnlyDictionary<string, EntityUid>> Assemblies, KsProcgenElectricalPlan? Electrical,
    KsProcgenElectricalSceneInspector Inspect)
{
    internal IReadOnlyList<KsProcgenElectricalSourceBinding> SourceBindings { get; init; } = [];
    internal int MaxSpawnedEntities => Owner.MaxSpawnedEntities;
    internal KsProcgenStageInitializationPhase InitializationPhase => Owner.InitializationPhase;
}

public sealed partial class KsProcgenOwnedElectricalSystem
{
    private KsProcgenElectricalScene SceneFor(KsProcgenOwnedStage stage) => new(stage, stage.GridUid, stage.Request,
        stage.Scene, stage.Entities, stage.Assemblies, stage.Electrical,
        (int maximum, out List<EntityUid> members, out int scanned) => _stages.InspectScene(stage, maximum, out members, out scanned));
}
