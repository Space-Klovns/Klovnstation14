using Content.Shared.Inventory.Events;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.NightVision;

/// <summary>
///     Gives the wearer of night vision a <see cref="PhosphorNightVisionRecipientComponent"/>, and refreshes their
///         night vision when it is put on or taken off.
/// </summary>
public sealed partial class WearablePhosphorNightVisionSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedPhosphorNightVisionSystem _nightVisionSystem = default!;
    [Dependency] private EntityQuery<PhosphorNightVisionComponent> _nightVisionQuery = default!;
    [Dependency] private EntityQuery<PhosphorNightVisionRecipientComponent> _recipientQuery = default!;

    [SubscribeLocalEvent]
    private void OnGotEquipped(Entity<WearablePhosphorNightVisionComponent> entity, ref GotEquippedEvent args)
    {
        if (!_gameTiming.IsFirstTimePredicted)
            return;

        if (_recipientQuery.TryComp(args.EquipTarget, out var existingRecipientComponent))
        {
            existingRecipientComponent.SourceUids.Add(entity);
            Dirty(args.EquipTarget, existingRecipientComponent);
            RefreshWearer(entity, args.EquipTarget);
            return;
        }

        if (_gameTiming.ApplyingState)
            return;

        var recipientComponent = Factory.GetComponent<PhosphorNightVisionRecipientComponent>();
        recipientComponent.SourceUids.Add(entity);

        AddComp(args.EquipTarget, recipientComponent);
        Dirty(args.EquipTarget, recipientComponent);
    }

    [SubscribeLocalEvent]
    private void OnGotUnequipped(Entity<WearablePhosphorNightVisionComponent> entity, ref GotUnequippedEvent args)
    {
        if (!_gameTiming.IsFirstTimePredicted)
            return;

        if (_recipientQuery.TryComp(args.EquipTarget, out var recipientComponent) &&
            recipientComponent.SourceUids.Remove(entity))
        {
            if (recipientComponent.SourceUids.Count == 0)
                RemComp(args.EquipTarget, recipientComponent);
            else
                Dirty(args.EquipTarget, recipientComponent);
        }

        RefreshWearer(entity, args.EquipTarget);
    }

    private void RefreshWearer(EntityUid gogglesUid, EntityUid wearerUid)
    {
        if (_nightVisionQuery.TryComp(gogglesUid, out var nightVisionComponent))
            _nightVisionSystem.RefreshOverlay(wearerUid, activeNightVision: (gogglesUid, nightVisionComponent));
    }
}
