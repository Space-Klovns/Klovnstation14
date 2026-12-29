using System.Linq;
using Content.Server.Stack;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.GenericSpriteFlick;
using Content.Shared._KS14.OreWell;
using Content.Shared.Interaction;
using Content.Shared.Power;
using Content.Shared.Stacks;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._KS14.OreWell;

public sealed partial class OreWellReceiverSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private OreWellSystem _oreWellSystem = default!;
    [Dependency] private StackSystem _stackSystem = default!;
    [Dependency] private KsGenericSpriteFlickSystem _spriteFlickSystem = default!;
    [Dependency] private AudioSystem _audioSystem = default!;
    [Dependency] private AppearanceSystem _appearanceSystem = default!;
    [Dependency] private IConfigurationManager _configurationManager = default!;

    /// <seealso cref="KsCCVars.OreWellReceiverInterval"/>
    private TimeSpan _interval = TimeSpan.FromSeconds(30d);
    private TimeSpan _nextUpdate = TimeSpan.MinValue;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_configurationManager, KsCCVars.OreWellReceiverInterval, SetInterval, invokeImmediately: true);
    }

    private void SetInterval(float seconds)
    {
        // A tick at the least: zero or less would deliver every tick, as fast as the server runs.
        _interval = TimeSpan.FromSeconds(Math.Max(seconds, (float)_gameTiming.TickPeriod.TotalSeconds));

        // A shorter interval takes effect now, not after the longer one already scheduled.
        var latestNextUpdate = _gameTiming.CurTime + _interval;
        if (_nextUpdate > latestNextUpdate)
            _nextUpdate = latestNextUpdate;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime - TimeSpan.FromSeconds(frameTime) + _interval;

        var activeCount = CountActive();
        if (activeCount == 0)
            return;

        var individualGenerated = _oreWellSystem.GenerateResourcesAndTake((float)_interval.TotalSeconds / activeCount);

        var receiverEnumerator = AllEntityQuery<OreWellReceiverComponent>();
        while (receiverEnumerator.MoveNext(out var uid, out var receiverComponent))
        {
            if (receiverComponent.Active)
                Deliver((uid, receiverComponent), individualGenerated);
        }
    }

    private int CountActive()
    {
        var count = 0;
        var receiverEnumerator = AllEntityQuery<OreWellReceiverComponent>();
        while (receiverEnumerator.MoveNext(out var receiverComponent))
        {
            if (receiverComponent.Active)
                count++;
        }

        return count;
    }

    /// <summary>
    ///     Hands a receiver its share of a cycle's ore, and whatever it is still owed.
    /// </summary>
    private void Deliver(Entity<OreWellReceiverComponent> entity, Dictionary<ProtoId<StackPrototype>, float> generated)
    {
        if (generated.Count == 0 &&
            entity.Comp.Debt.Count == 0)
            return;

        var transformComponent = Transform(entity);
        var spawnCoordinates = new EntityCoordinates(transformComponent.ParentUid, transformComponent.LocalPosition);

        var spawnedAnything = false;

        // Ore that is owed, but that no well makes any more. Paying changes the debts, hence the copy.
        foreach (var resourceId in entity.Comp.Debt.Keys.ToArray())
        {
            if (!generated.ContainsKey(resourceId))
                spawnedAnything |= TrySpawnOre(entity, resourceId, amount: 0f, spawnCoordinates);
        }

        foreach (var (resourceId, amount) in generated)
        {
            spawnedAnything |= TrySpawnOre(entity, resourceId, amount, spawnCoordinates);
        }

        if (!spawnedAnything)
            return;

        if (entity.Comp.FlickLayerKey is { } layerKey)
            _spriteFlickSystem.Flick(entity.Owner, layerKey, entity.Comp.FlickState);

        if (entity.Comp.Sound is { } soundSpecifier)
            _audioSystem.PlayPvs(soundSpecifier, spawnCoordinates);
    }

    /// <summary>
    ///     Spawns <paramref name="amount"/> of an ore and what is owed of it, as far as one stack holds, and keeps the
    ///         rest as debt.
    /// </summary>
    /// <returns>Whether anything was spawned: under one whole ore, it is all owed.</returns>
    private bool TrySpawnOre(Entity<OreWellReceiverComponent> entity, ProtoId<StackPrototype> resourceId, float amount, EntityCoordinates coordinates)
    {
        var resource = ProtoMan.Index(resourceId);

        var paidAmount = amount + entity.Comp.Debt.GetValueOrDefault(resourceId);
        var spawnedAmount = (int)Math.Min(paidAmount, resource.MaxCount ?? int.MaxValue);

        var debt = paidAmount - spawnedAmount;
        if (debt > 0)
            entity.Comp.Debt[resourceId] = debt;
        else
            entity.Comp.Debt.Remove(resourceId);

        if (spawnedAmount <= 0)
            return false;

        var resourceUid = Spawn(resource.Spawn, coordinates);
        _stackSystem.SetCount((resourceUid, null), spawnedAmount);
        return true;
    }

    private void SetActive(Entity<OreWellReceiverComponent> entity, bool active)
    {
        if (entity.Comp.Active == active)
            return;

        entity.Comp.Active = active;
        _audioSystem.PlayPvs(active ? entity.Comp.EnableSound : entity.Comp.DisableSound, entity.Owner);
        _appearanceSystem.SetData(entity.Owner, OreWellReceiverVisuals.Active, active);
    }

    [SubscribeLocalEvent]
    private void OnActivateInWorld(Entity<OreWellReceiverComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        entity.Comp.Enabled = !entity.Comp.Enabled;

        if (entity.Comp.Powered)
            SetActive(entity, entity.Comp.Enabled);
    }

    [SubscribeLocalEvent]
    private void OnPowerChanged(Entity<OreWellReceiverComponent> entity, ref PowerChangedEvent args)
    {
        if (entity.Comp.Powered == args.Powered)
            return;

        entity.Comp.Powered = args.Powered;

        if (args.Powered &&
            entity.Comp.Enabled)
            SetActive(entity, true);
        else
            SetActive(entity, false);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<OreWellReceiverComponent> entity, ref ComponentShutdown args)
    {
        SetActive(entity, false);
    }

    [SubscribeLocalEvent]
    private void OnPaused(Entity<OreWellReceiverComponent> entity, ref EntityPausedEvent args)
    {
        SetActive(entity, false);
    }

    // Pausing switched it off, and the power doesn't change on unpausing, so nothing else would switch it back on.
    [SubscribeLocalEvent]
    private void OnUnpaused(Entity<OreWellReceiverComponent> entity, ref EntityUnpausedEvent args)
    {
        SetActive(entity, entity.Comp.Powered && entity.Comp.Enabled);
    }
}
