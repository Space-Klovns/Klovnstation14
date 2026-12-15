// KS14: moved from Content.Server/Gatherable to Content.Shared/Gatherable so gathering can be predicted.
using Content.Shared._KS14.Gathering; // KS14
using Content.Shared._KS14.PredictedSpawning; // KS14
using Content.Shared._KS14.Random.Helpers; // KS14
using Content.Shared.Destructible;
using Content.Shared.EntityTable;
using Content.Shared.Gatherable.Components;
using Content.Shared.Interaction;
using Content.Shared.Projectiles; // KS14
using Content.Shared.Tag;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Whitelist;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network; // KS14
using Robust.Shared.Player; // KS14
using Robust.Shared.Timing;

namespace Content.Shared.Gatherable;

/// <summary>
/// System for handling collecting items from in-the-world structures,
/// like gathering mushrooms or some rare herbs.
/// </summary>
public sealed partial class GatherableSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedDestructibleSystem _destructible = default!;
    [Dependency] private EntityTableSystem _entityTable = default!;
    [Dependency] private TagSystem _tagSystem = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private INetManager _net = default!; // KS14
    [Dependency] private KsSharedPredictedSpawnSystem _ksPredictedSpawnSystem = default!; // KS14
    [Dependency] private KsSharedGatheringPredictionSystem _ksGatheringPredictionSystem = default!; // KS14

    /// <summary>
    /// If a gatherable entity is attacked with a tool that passes the tool entity whitelist (or if that whitelist doesn't exist), then it will be gathered.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAttacked(Entity<GatherableComponent> gatherable, ref AttackedEvent args)
    {
        if (_whitelistSystem.IsWhitelistFailOrNull(gatherable.Comp.ToolWhitelist, args.Used))
            return;

        Gather(gatherable.AsNullable(), args.User);
    }

    /// <summary>
    /// If a gatherable entity is activated by a user that passes the tool entity whitelist (or if that whitelist doesn't exist), then it will be gathered.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnActivate(Entity<GatherableComponent> gatherable, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        if (_whitelistSystem.IsWhitelistFailOrNull(gatherable.Comp.ToolWhitelist, args.User))
            return;

        Gather(gatherable.AsNullable(), args.User);
        args.Handled = true;
    }

    /// <summary>
    /// Destroys the gathered entity, plays a sound if it has <see cref="SoundOnGatherComponent"/>, and spawns loot if possible.
    /// </summary>
    /// <param name="gathered">The entity that was gathered.</param>
    /// <param name="gatherer">The entity that gathered it.</param>
    /// <param name="predictionSource">The predicted entity whose one-off effects are gated, and whose shot seeds loot.</param>
    public void Gather(Entity<GatherableComponent?> gathered, EntityUid? gatherer = null, EntityUid? predictionSource = null)
    {
        if (!Resolve(gathered, ref gathered.Comp))
            return;

        // A contact event from destroying the gathered entity's contacts must not gather it twice.
        if (EntityManager.IsQueuedForDeletion(gathered.Owner) || TerminatingOrDeleted(gathered.Owner))
            return;

        // KS14 start: predicted gathering, kept-copy handover, and deterministic shared loot
        var effectSource = predictionSource ?? gathered.Owner;
        var keptCopy = predictionSource is { } source && _ksPredictedSpawnSystem.IsKeptLocally(source);
        var coordinates = Transform(gathered).Coordinates;

        if (TryComp<SoundOnGatherComponent>(gathered, out var soundComp))
        {
            EntityUid? audioUser = gatherer;
            if (predictionSource is { } soundSource &&
                TryComp<ProjectileComponent>(soundSource, out var projectileComponent))
            {
                audioUser = projectileComponent.Shooter;
            }

            if (_net.IsServer)
                _audio.PlayPredicted(soundComp.Sound, coordinates, audioUser);
            else if (_ksPredictedSpawnSystem.IsFirstTimePredicted(effectSource))
                _audio.PlayStatic(soundComp.Sound, Filter.Local(), coordinates, recordReplay: false);
        }

        if (keptCopy)
        {
            // Raise the same events DestroyEntity would, then let the client delete the rock. Queueing the deletion
            //      itself has to wait until outside this collision handler, where it would disturb the contact list.
            var attemptEvent = new DestructionAttemptEvent();
            RaiseLocalEvent(gathered.Owner, attemptEvent);
            if (!attemptEvent.Cancelled)
            {
                var destroyedEvent = new DestructionEventArgs();
                RaiseLocalEvent(gathered.Owner, destroyedEvent);
                _ksGatheringPredictionSystem.DeleteKeptGathered(gathered.Owner);
            }
        }
        else
        {
            // Complete the gathering process
            _destructible.DestroyEntity(gathered);
        }

        // Spawn the loot!
        if (gathered.Comp.Loot == null)
            return;

        var shotSeed = predictionSource is { } seedSource ? _ksPredictedSpawnSystem.GetShotSeed(seedSource) : null;
        // Direct gathering has no shot seed, and client and server run its input on different ticks when the client
        //      predicts ahead. Seeded by the gathered entity alone, both sides agree and two same-tick rocks still differ.
        var seed = predictionSource == null ? 0 : shotSeed ?? (int)_timing.CurTick.Value;
        var random = KsSharedRandomExtensions.RandomWithHashCodeCombinedSeed(
            seed,
            KsSharedRandomExtensions.GetNetId(gathered.Owner, EntityManager));

        foreach (var (tag, table) in gathered.Comp.Loot)
        {
            if (tag != "All" && gatherer != null && !_tagSystem.HasTag(gatherer.Value, tag))
                continue;

            foreach (var loot in _entityTable.GetSpawns(table, random))
            {
                var spawnCoordinates = coordinates.Offset(random.NextVector2(gathered.Comp.GatherOffset));
                if (_net.IsServer)
                    Spawn(loot, spawnCoordinates);
                else if (keptCopy)
                {
                    if (_ksPredictedSpawnSystem.IsFirstTimePredicted(effectSource))
                        _ksGatheringPredictionSystem.SpawnKeptLoot(loot, spawnCoordinates);
                }
                else
                    PredictedSpawnAtPosition(loot, spawnCoordinates);
            }
        }
        // KS14 end
    }
}
