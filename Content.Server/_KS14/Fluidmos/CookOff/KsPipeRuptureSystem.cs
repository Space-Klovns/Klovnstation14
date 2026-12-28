using System.Numerics;
using Content.Server._KS14.Chemistry.Explosion;
using Content.Server.NodeContainer.NodeGroups;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Destructible;
using Content.Shared.NodeContainer;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Fluidmos.CookOff;

/// <summary>
///     The chain of ruptures a cooked-off pipe net bursts in (<see cref="KsPipeCookOffSystem"/>), which runs to its end
///         once started.
/// </summary>
public sealed partial class KsPipeRuptureSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFluidmosPropertiesSystem _propertiesSystem = default!;
    [Dependency] private KsFluidmosTileSystem _tileSystem = default!;
    [Dependency] private KsSolutionExplosionSystem _solutionExplosionSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private SharedDestructibleSystem _destructibleSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<KsPipeCookOffComponent> _cookOffQuery = default!;
    [Dependency] private EntityQuery<NodeContainerComponent> _nodeContainerQuery = default!;

    /// <summary>
    ///     Time between one pipe in a chain bursting and the next.
    /// </summary>
    public static readonly TimeSpan ChainDelay = TimeSpan.FromSeconds(0.25);

    private static readonly SoundSpecifier BurstSound = new SoundCollectionSpecifier("MetalBreak",
        AudioParams.Default.WithVariation(0.15f));

    /// <summary>
    ///     The share of the net's explosive fluid the ruptures spray onto their tiles, as liquid: hot enough, it lights.
    ///         The rest goes into the explosions. <see cref="KsCCVars.AtmosPipeCookOffSpillFraction"/>, clamped to 0–1.
    /// </summary>
    private float _spillFraction;

    private readonly List<(EntityUid Uid, KsPipeCookOffComponent Component)> _dueRuptures = new();
    private readonly List<KsFluidReagentKey> _explosiveKeys = new();

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.AtmosPipeCookOffSpillFraction,
            value => _spillFraction = Math.Clamp(value, 0f, 1f), invokeImmediately: true);
    }

    /// <summary>
    ///     Bursts the pipes whose turn it is. <see cref="KsPipeCookOffSystem"/> calls it every tick, for the chain's
    ///         spacing; few pipes ever carry the component.
    /// </summary>
    /// <remarks>
    ///     Called rather than an update of its own, which would move the blasts to the other side of the explosion
    ///         system's update.
    /// </remarks>
    public void RuptureDuePipes()
    {
        var curTime = _gameTiming.CurTime;
        _dueRuptures.Clear();
        var targetQuery = EntityQueryEnumerator<KsPipeCookOffComponent>();
        while (targetQuery.MoveNext(out var uid, out var cookOffComponent))
        {
            if (cookOffComponent.RuptureAt is { } ruptureAt && ruptureAt <= curTime)
                _dueRuptures.Add((uid, cookOffComponent));
        }

        // Outside the walk: bursting deletes the pipe and changes its net.
        foreach (var (uid, cookOffComponent) in _dueRuptures)
            Rupture((uid, cookOffComponent));
    }

    /// <summary>
    ///     Takes the net's explosive fluid for the blasts and the spray, and times each target's rupture: the first bend
    ///         at once, then the rest in order of distance from it.
    /// </summary>
    /// <param name="power">The net's explosive power.</param>
    /// <param name="targets">The rattling pipes, which this puts in the order they burst.</param>
    public void StartChain(PipeNet net, KsFluidMixture fluid, float power, List<EntityUid> targets)
    {
        var spill = TakeExplosives(fluid);
        spill.Multiply(1f / targets.Count);
        var explosionPower = power * (1f - _spillFraction) / targets.Count;

        var firstIndex = targets.FindIndex(IsBendPipe);
        if (firstIndex > 0)
            (targets[0], targets[firstIndex]) = (targets[firstIndex], targets[0]);

        var origin = _transformSystem.GetWorldPosition(targets[0]);
        targets.Sort(1, targets.Count - 1, Comparer<EntityUid>.Create((a, b) =>
            Vector2.DistanceSquared(_transformSystem.GetWorldPosition(a), origin)
                .CompareTo(Vector2.DistanceSquared(_transformSystem.GetWorldPosition(b), origin))));

        var curTime = _gameTiming.CurTime;
        for (var i = 0; i < targets.Count; i++)
        {
            var cookOffComponent = _cookOffQuery.Comp(targets[i]);
            cookOffComponent.RuptureAt = curTime + ChainDelay * i;
            cookOffComponent.Power = explosionPower;
            cookOffComponent.Spill = spill.Clone();
            cookOffComponent.SpillTemperature = net.Air.Temperature;
        }
    }

    private bool IsBendPipe(EntityUid uid)
    {
        if (!_nodeContainerQuery.TryComp(uid, out var nodeContainerComponent))
            return false;

        foreach (var node in nodeContainerComponent.Nodes.Values)
        {
            if (node is PipeNode pipeNode && KsPipeCookOffSystem.IsBend(pipeNode.CurrentPipeDirection))
                return true;
        }

        return false;
    }

    private void Rupture(Entity<KsPipeCookOffComponent> entity)
    {
        if (TerminatingOrDeleted(entity.Owner))
            return;

        var coordinates = _transformSystem.GetMoverCoordinates(entity.Owner);
        var mapCoordinates = _transformSystem.GetMapCoordinates(entity.Owner);

        // Lands next tick, after this blast has passed: the spray lights if it is hot enough by itself, or if a later
        //      burst reaches it.
        if (entity.Comp.Spill is { } spill)
            _tileSystem.QueueSpill(coordinates, spill, entity.Comp.SpillTemperature);

        _audioSystem.PlayPvs(BurstSound, coordinates);
        _destructibleSystem.DestroyEntity(entity.Owner);

        if (mapCoordinates.MapId != MapId.Nullspace)
            _solutionExplosionSystem.QueueExplosion(mapCoordinates, entity.Comp.Power);
    }

    /// <summary>
    ///     Removes every explosive reagent from the fluid, so what is left of the net doesn't go off again.
    /// </summary>
    /// <returns><see cref="_spillFraction"/> of them, as liquid, for the ruptures to spray.</returns>
    private KsFluidMixture TakeExplosives(KsFluidMixture fluid)
    {
        var spill = new KsFluidMixture();
        _explosiveKeys.Clear();
        foreach (var (key, amount) in fluid.Reagents)
        {
            if (!_propertiesSystem.TryGetProperties(key.Prototype, out var properties) || properties.ExplosivePower <= 0f)
                continue;

            _explosiveKeys.Add(key);
            spill.AddLiquid(key, KsPipeCookOffSystem.Units(amount, properties) * _spillFraction);
        }

        foreach (var key in _explosiveKeys)
            fluid.SetAmount(key, default);

        return spill;
    }
}
