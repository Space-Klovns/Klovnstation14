using System.Linq;
using System.Numerics;
using Content.Server.Administration.Managers;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Power.NodeGroups;
using Content.Shared.Administration;
using Content.Shared.GameTicking;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenLivePowerTarget(EntityUid Receiver, EntityUid Provider, float MinimumWatts, EntityUid? Source = null);
internal sealed record KsProcgenLivePowerDelivery(KsProcgenLivePowerTarget Target, float? LowestWatts, int UnmetSamples,
    KsProcgenLivePowerSourceWindow? SourceWindow);
internal sealed record KsProcgenLivePowerResult(GameTick? FirstSample, GameTick? LastSample, int Samples,
    string? IssueCode, IReadOnlyList<KsProcgenLivePowerDelivery> Deliveries)
{
    public bool AllLoadsMet => IssueCode == null && Samples > 0 && Deliveries.All(delivery => delivery.UnmetSamples == 0);
}

/// <summary>Records native load delivery on an initialized, already-running grid through actual server ticks.</summary>
public sealed partial class KsProcgenLivePowerSystem : EntitySystem
{
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedMapSystem _maps = default!;

    internal const int MaximumTargets = 32;
    internal const int MaximumTicks = 3600;
    private const int MaximumJobs = 8;
    private readonly List<Watch> _watches = new();

    private sealed class Binding(KsProcgenLivePowerTarget target, Vector2 receiverPosition, Vector2 providerPosition)
    {
        public readonly KsProcgenLivePowerTarget Target = target;
        public readonly Vector2 ReceiverPosition = receiverPosition;
        public readonly Vector2 ProviderPosition = providerPosition;
        public ApcNet? ObservedNetwork;
        public float? LowestWatts;
        public int UnmetSamples;
        public float Received;
        public bool Met;
        public SourcePath? SourcePath;
        public SourceSample SourceSample;
        public SourceAccumulator? SourceFlow = target.Source == null ? null : new();
    }

    private sealed class Watch(ICommonSession? owner, EntityUid grid, EntityUid map, MapId mapId,
        int startupTicks, int requestedSamples, Binding[] bindings, Action<KsProcgenLivePowerResult> report, object? jobOwner, Action? onSample)
    {
        public readonly ICommonSession? Owner = owner;
        public readonly object? JobOwner = jobOwner;
        public readonly EntityUid Grid = grid;
        public readonly EntityUid Map = map;
        public readonly MapId MapId = mapId;
        public readonly Binding[] Bindings = bindings;
        public readonly int RequestedSamples = requestedSamples;
        public readonly Action<KsProcgenLivePowerResult> Report = report;
        public readonly Action? OnSample = onSample;
        public int StartupTicks = startupTicks;
        public int Samples;
        public GameTick? FirstSample;
        public GameTick? LastSample;
    }

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(PowerNetSystem));
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _watches.Clear());
    }

    public override void Shutdown()
    {
        _watches.Clear();
        base.Shutdown();
    }

    internal bool TryStart(ICommonSession? owner, EntityUid grid, IReadOnlyList<KsProcgenLivePowerTarget> targets,
        int startupTicks, int sampleTicks, Action<KsProcgenLivePowerResult> report, out string? issue, object? jobOwner = null,
        Action? onSample = null)
    {
        issue = null;
        if (!CanInspect(owner))
            issue = "LivePowerPermissionRequired";
        else if (_watches.Count >= MaximumJobs || _watches.Any(watch => ReferenceEquals(watch.Owner, owner)))
            issue = "LivePowerWatchBusy";
        else if (startupTicks is < 0 or >= MaximumTicks || sampleTicks < 1 || sampleTicks > MaximumTicks - startupTicks ||
            targets.Count is < 1 or > MaximumTargets || sampleTicks < 2 && targets.Any(target => target.Source != null))
            issue = "LivePowerWatchInvalidLimits";
        else if (TryComp<MapGridComponent>(grid, out _) && TryComp(grid, out TransformComponent? frame) &&
                 frame.MapUid is { } map && IsRunning(grid, map, frame.MapID))
        {
            var receivers = new HashSet<EntityUid>();
            var bindings = new Binding[targets.Count];
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];
                if (!float.IsFinite(target.MinimumWatts) || target.MinimumWatts <= 0 || !receivers.Add(target.Receiver) ||
                    !TryGetMember(grid, target.Receiver, out var receiverPosition) ||
                    !TryGetMember(grid, target.Provider, out var providerPosition) ||
                    !HasComp<ApcPowerReceiverComponent>(target.Receiver) ||
                    !HasComp<ExtensionCableReceiverComponent>(target.Receiver) ||
                    !HasComp<ApcPowerProviderComponent>(target.Provider) ||
                    !HasComp<ExtensionCableProviderComponent>(target.Provider) ||
                    target.Source is { } source && (!TryGetMember(grid, source, out _) ||
                        !HasComp<PowerSupplierComponent>(source)))
                {
                    issue = "LivePowerWatchInvalidBinding";
                    return false;
                }
                bindings[index] = new(target, receiverPosition, providerPosition);
            }

            _watches.Add(new(owner, grid, map, frame.MapID, startupTicks, sampleTicks, bindings, report, jobOwner, onSample));
            return true;
        }
        else
            issue = "LivePowerRunningGridRequired";

        return false;
    }

    internal bool Cancel(ICommonSession? owner, object? jobOwner = null) =>
        _watches.RemoveAll(watch => ReferenceEquals(watch.Owner, owner) && ReferenceEquals(watch.JobOwner, jobOwner)) != 0;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        foreach (var watch in _watches.ToArray())
        {
            if (!_watches.Contains(watch))
                continue;
            if (!CanInspect(watch.Owner))
            {
                _watches.Remove(watch);
                continue;
            }
            if (!IsRunning(watch.Grid, watch.Map, watch.MapId))
            {
                Finish(watch, "LivePowerMapDrift");
                continue;
            }
            if (watch.StartupTicks > 0)
            {
                watch.StartupTicks--;
                continue;
            }
            var issue = Sample(watch, frameTime);
            if (issue != null || watch.Samples == watch.RequestedSamples)
                Finish(watch, issue);
        }
    }

    private string? Sample(Watch watch, float frameTime)
    {
        var tick = _timing.CurTick;
        if (watch.LastSample is { } last && tick.Value - last.Value != 1)
            return "LivePowerSampleDiscontinuity";

        foreach (var binding in watch.Bindings)
        {
            var target = binding.Target;
            if (!TryGetMember(watch.Grid, target.Receiver, out var receiverPosition) ||
                !TryGetMember(watch.Grid, target.Provider, out var providerPosition) ||
                receiverPosition != binding.ReceiverPosition || providerPosition != binding.ProviderPosition ||
                !TryComp(target.Receiver, out ApcPowerReceiverComponent? receiver) ||
                !TryComp(target.Receiver, out ExtensionCableReceiverComponent? extension) ||
                !TryComp(target.Provider, out ApcPowerProviderComponent? provider) ||
                !TryComp(target.Provider, out ExtensionCableProviderComponent? cable) ||
                extension.Provider is not { } link || link.Owner != target.Provider || !ReferenceEquals(link.Comp, cable) ||
                !extension.Connectable || !cable.Connectable || !ReferenceEquals(receiver.Provider, provider) ||
                provider.Net is not ApcNet network || network.Removed || network.Apcs.Count == 0 ||
                receiver.NetworkLoad.LinkedNetwork != network.NetworkNode.Id ||
                binding.ObservedNetwork is { } observed && !ReferenceEquals(observed, network))
                return "LivePowerProviderDrift";

            var watts = receiver.PowerReceived;
            var demand = receiver.Load;
            if (!float.IsFinite(watts) || watts < 0 || !float.IsFinite(demand) || demand < 0)
                return "LivePowerReadbackInvalid";

            if (target.Source is { } source &&
                !TryReadSourceSample(watch.Grid, network, source, frameTime, binding))
                return "LivePowerSourcePathUnverified";

            binding.ObservedNetwork = network;
            binding.Received = watts;
            var minimum = Math.Max(demand, target.MinimumWatts);
            binding.Met = receiver.Powered && !receiver.PowerDisabled && !receiver.NetworkLoad.Paused &&
                demand >= target.MinimumWatts && (double) watts >= minimum * (1.0 - 0.0001);
        }

        // Commit the sample only after every binding was read. All rows describe the same ticks.
        foreach (var binding in watch.Bindings)
        {
            binding.LowestWatts = Math.Min(binding.LowestWatts ?? binding.Received, binding.Received);
            if (!binding.Met)
                binding.UnmetSamples++;
            binding.SourceFlow?.Add(binding.SourceSample);
        }
        watch.FirstSample ??= tick;
        watch.LastSample = tick;
        watch.Samples++;
        watch.OnSample?.Invoke();
        return null;
    }

    private bool TryGetMember(EntityUid grid, EntityUid member, out Vector2 position)
    {
        position = default;
        if (!TryComp(member, out TransformComponent? transform) || !transform.Anchored || transform.ParentUid != grid ||
            !TryComp(member, out MetaDataComponent? metadata) || metadata.EntityPaused ||
            metadata.EntityLifeStage != EntityLifeStage.MapInitialized || EntityManager.IsQueuedForDeletion(member))
            return false;

        position = transform.LocalPosition;
        return float.IsFinite(position.X) && float.IsFinite(position.Y);
    }

    private bool IsRunning(EntityUid grid, EntityUid map, MapId mapId) =>
        TryComp(grid, out TransformComponent? transform) && transform.MapID == mapId && transform.MapUid == map &&
        !EntityManager.IsQueuedForDeletion(grid) && !Terminating(grid) && !EntityManager.IsQueuedForDeletion(map) &&
        !Terminating(map) && _maps.IsInitialized(mapId) && !_maps.IsPaused(mapId);

    private bool CanInspect(ICommonSession? owner) => owner == null ||
        owner.Status != SessionStatus.Disconnected && _admins.HasAdminFlag(owner, AdminFlags.Mapping);

    private void Finish(Watch watch, string? issue)
    {
        _watches.Remove(watch);
        var deliveries = watch.Bindings.Select(binding => new KsProcgenLivePowerDelivery(binding.Target,
            binding.LowestWatts, binding.UnmetSamples, binding.SourceFlow?.Finish())).ToArray();
        var result = new KsProcgenLivePowerResult(watch.FirstSample, watch.LastSample, watch.Samples,
            issue, Array.AsReadOnly(deliveries));
        try
        {
            watch.Report(result);
        }
        catch (Exception exception)
        {
            Log.Debug($"Live power watch recipient failed: {exception}");
        }
    }
}
