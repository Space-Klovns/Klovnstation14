using System.Linq;
using Content.Server.Ghost;
using Content.Shared.Ghost;
using Robust.Shared.Random;

namespace Content.Server._KS14.Ghost;

/// <summary>
///     The boo action for <see cref="KsBooPerformerComponent"/>, as <see cref="GhostSystem"/> does it for ghosts.
/// </summary>
public sealed partial class KsBooPerformerSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private GhostSystem _ghostSystem = default!;
    [Dependency] private IRobustRandom _random = default!;

    // Not Entity<T>: BooActionEvent is a by-value class event.
    [SubscribeLocalEvent]
    private void OnBoo(EntityUid uid, KsBooPerformerComponent component, BooActionEvent args)
    {
        if (args.Handled)
            return;

        var targetUids = _entityLookupSystem.GetEntitiesInRange(args.Performer, component.BooRadius).ToList();
        _random.Shuffle(targetUids);

        var booCount = 0;
        foreach (var targetUid in targetUids)
        {
            if (booCount >= component.BooMaxTargets)
                break;

            if (_ghostSystem.DoGhostBooEvent(targetUid))
                booCount++;
        }

        args.Handled = true;
    }
}
