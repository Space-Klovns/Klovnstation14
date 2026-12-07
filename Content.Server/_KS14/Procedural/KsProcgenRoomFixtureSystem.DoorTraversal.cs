using System.Linq;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Shared.Atmos;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostedDoorTraversalObservation(Vector2i Threshold, int Ticks, string? IssueCode, string? PortId = null);

public sealed partial class KsProcgenRoomFixtureSystem
{
    [Dependency] private IGameTiming _doorProbeTiming = default!;
    [Dependency] private SharedInteractionSystem _doorProbeInteraction = default!;
    [Dependency] private SharedMapSystem _doorProbeMaps = default!;

    internal const string HostedDoorProbeActor = "KsProcgenDoorProbeActor";
    private const int MaximumDoorProbeTicks = 300;
    private const float DoorProbeSpeed = 2.5f;
    private const float CenterTolerance = 0.08f;
    private const float LaneTolerance = 0.18f;

    internal sealed class HostedDoorProbe(KsProcgenHostedPowerScene scene, EntityUid door, EntityUid actor,
        Vector2i threshold, Vector2 start, Vector2 direction)
    {
        internal readonly KsProcgenHostedPowerScene Scene = scene;
        internal readonly EntityUid Door = door;
        internal readonly EntityUid Actor = actor;
        internal readonly Vector2i Threshold = threshold;
        internal readonly Vector2 Start = start;
        internal readonly Vector2 Direction = direction;
        internal DoorProbePhase Phase;
        internal GameTick? LastTick;
        internal int Ticks;
        internal float PreviousProgress;
        internal bool CrossedThreshold;
        internal KsProcgenHostedDoorTraversalObservation? Result;
    }

    internal enum DoorProbePhase : byte { ActivateOpen, WaitForOpen, Crossing, WaitForClose }

    internal bool TryPrepareHostedDoorProbe(KsProcgenHostedPowerScene scene, EntityUid door, EntityUid actor,
        Vector2i inside, Vector2i threshold, Vector2i outside, out HostedDoorProbe? probe)
    {
        probe = null;
        var lane = threshold - inside;
        if (lane is not ({ X: 0, Y: 1 or -1 } or { Y: 0, X: 1 or -1 }) || threshold + lane != outside)
            return false;
        if (scene.SourceFrame == null || !scene.Members.Contains(door) || !scene.Members.Contains(actor) ||
            !TryComp(scene.Grid, out MapGridComponent? grid) || grid.TileSize != 1 ||
            !_doorProbeMaps.TryGetTileRef(scene.Grid, grid, inside, out var first) || first.Tile.IsEmpty ||
            !_doorProbeMaps.TryGetTileRef(scene.Grid, grid, threshold, out var middle) || middle.Tile.IsEmpty ||
            !_doorProbeMaps.TryGetTileRef(scene.Grid, grid, outside, out var last) || last.Tile.IsEmpty ||
            !TryComp(door, out MetaDataComponent? doorMetadata) ||
            !KsProcgenOwnedStageSystem.IsStandardHostedAirlock(doorMetadata.EntityPrototype?.ID) ||
            !TryComp(actor, out MetaDataComponent? actorMetadata) || actorMetadata.EntityPrototype?.ID != HostedDoorProbeActor)
            return false;

        var prepared = new HostedDoorProbe(scene, door, actor, threshold, Center(inside), lane);
        if (!TryReadDoorProbe(prepared, out _, out var actorPose, out _, out _) ||
            Vector2.DistanceSquared(actorPose.LocalPosition, prepared.Start) > CenterTolerance * CenterTolerance)
            return false;
        probe = prepared;
        return true;
    }

    // Advances once on each real server tick. The owning coordinator handles retirement.
    internal KsProcgenHostedDoorTraversalObservation? SampleHostedDoorProbe(HostedDoorProbe probe)
    {
        if (probe.Result != null)
            return probe.Result;
        var tick = _doorProbeTiming.CurTick;
        if (probe.LastTick is { } previous)
        {
            if (tick == previous)
                return null;
            if (tick.Value - previous.Value != 1)
                return Finish("HostedDoorProbeTickDiscontinuity");
        }
        probe.LastTick = tick;
        if (++probe.Ticks > MaximumDoorProbeTicks)
            return Finish("HostedDoorProbeDeadline");
        if (!TryReadDoorProbe(probe, out var door, out var pose, out var doorBody, out var actorBody))
            return Finish("HostedDoorProbeSceneDrift");
        if (!door.ChangeAirtight || !TryComp(probe.Door, out AirtightComponent? seal))
            return Finish("HostedDoorProbeSealUnavailable");
        var laneEdges = probe.Direction.X == 0 ? AtmosDirection.North | AtmosDirection.South :
            AtmosDirection.East | AtmosDirection.West;

        var offset = pose.LocalPosition - probe.Start;
        var progress = Vector2.Dot(offset, probe.Direction);
        var lateral = offset - progress * probe.Direction;
        if (!float.IsFinite(progress) || !float.IsFinite(lateral.LengthSquared()) ||
            lateral.LengthSquared() > LaneTolerance * LaneTolerance ||
            progress < -CenterTolerance || progress > 2 + LaneTolerance)
            return Finish("HostedDoorProbeLeftLane");

        switch (probe.Phase)
        {
            case DoorProbePhase.ActivateOpen:
                if (TryComp(probe.Door, out AirlockComponent? airlock) && !airlock.Powered)
                    return Finish("HostedDoorProbePowerUnavailable");
                if (!Sealed())
                    return Finish("HostedDoorProbeInitialSealMissing");
                if (MathF.Abs(progress) > CenterTolerance || door.State != DoorState.Closed || !door.ClickOpen ||
                    !doorBody.CanCollide || !_doorProbeInteraction.InteractionActivate(probe.Actor, probe.Door) ||
                    door.State is not (DoorState.Opening or DoorState.Open))
                    return Finish("HostedDoorProbeOpenRejected");
                probe.Phase = DoorProbePhase.WaitForOpen;
                break;
            case DoorProbePhase.WaitForOpen:
                if (door.State == DoorState.Open && !doorBody.CanCollide)
                {
                    if (seal.AirBlocked)
                        return Finish("HostedDoorProbeSealDidNotOpen");
                    probe.Phase = DoorProbePhase.Crossing;
                    probe.PreviousProgress = progress;
                    Drive();
                }
                else if (door.State != DoorState.Opening)
                    return Finish("HostedDoorProbeOpenInterrupted");
                break;
            case DoorProbePhase.Crossing:
                if (door.State != DoorState.Open || doorBody.CanCollide || seal.AirBlocked ||
                    MathF.Abs(progress - probe.PreviousProgress) > 0.25f)
                    return Finish("HostedDoorProbeCrossingInterrupted");
                probe.PreviousProgress = progress;
                probe.CrossedThreshold |= MathF.Abs(progress - 1f) <= 0.25f;
                if (progress < 2 - CenterTolerance)
                {
                    Drive();
                    break;
                }

                _physics.SetLinearVelocity(probe.Actor, Vector2.Zero, body: actorBody);
                if (!probe.CrossedThreshold || !_doorProbeInteraction.InteractionActivate(probe.Actor, probe.Door) ||
                    door.State is not (DoorState.Closing or DoorState.Closed))
                    return Finish("HostedDoorProbeCloseRejected");
                probe.Phase = DoorProbePhase.WaitForClose;
                break;
            case DoorProbePhase.WaitForClose:
                if (progress < 2 - LaneTolerance)
                    return Finish("HostedDoorProbeCrossingLost");
                if (door.State == DoorState.Closed && doorBody.CanCollide)
                    return Finish(Sealed() ? null : "HostedDoorProbeSealDidNotClose");
                if (door.State != DoorState.Closing)
                    return Finish("HostedDoorProbeCloseInterrupted");
                break;
        }
        return null;

        bool Sealed() => seal.AirBlocked && (seal.AirBlockedDirection & laneEdges) == laneEdges;

        void Drive()
        {
            var world = _hostFixtureTransforms.GetWorldRotation(probe.Scene.Grid).RotateVec(probe.Direction);
            _physics.SetLinearVelocity(probe.Actor, world * DoorProbeSpeed, body: actorBody);
        }

        KsProcgenHostedDoorTraversalObservation Finish(string? issue)
        {
            if (TryReadDoorProbe(probe, out _, out _, out _, out var body))
                _physics.SetLinearVelocity(probe.Actor, Vector2.Zero, body: body);
            return probe.Result = new(probe.Threshold, probe.Ticks, issue);
        }
    }

    private bool TryReadDoorProbe(HostedDoorProbe probe, out DoorComponent door, out TransformComponent actorPose,
        out PhysicsComponent doorBody, out PhysicsComponent actorBody)
    {
        door = null!;
        actorPose = null!;
        doorBody = null!;
        actorBody = null!;
        var scene = probe.Scene;
        return scene.SourceFrame is { } source && source.MapId != scene.MapId &&
            _doorProbeMaps.TryGetMap(source.MapId, out var original) && original == source.Map &&
            _doorProbeMaps.IsPaused(source.MapId) &&
            _doorProbeMaps.TryGetMap(scene.MapId, out var detached) && detached == scene.Map &&
            !_doorProbeMaps.IsPaused(scene.MapId) && _doorProbeMaps.IsInitialized(scene.MapId) &&
            TryComp(scene.Grid, out TransformComponent? gridPose) && gridPose.ParentUid == scene.Map &&
            TryComp(probe.Door, out TransformComponent? doorPose) && doorPose.ParentUid == scene.Grid &&
            doorPose.Anchored && Vector2.DistanceSquared(doorPose.LocalPosition, Center(probe.Threshold)) <=
                CenterTolerance * CenterTolerance &&
            TryComp(probe.Actor, out actorPose!) && actorPose.ParentUid == scene.Grid && !actorPose.Anchored &&
            TryComp(probe.Door, out door!) && TryComp(probe.Door, out doorBody!) &&
            TryComp(probe.Actor, out actorBody!) && actorBody.CanCollide &&
            !EntityManager.IsQueuedForDeletion(probe.Actor) && !EntityManager.IsQueuedForDeletion(probe.Door);
    }

    private static Vector2 Center(Vector2i cell) => new(cell.X + 0.5f, cell.Y + 0.5f);
}
