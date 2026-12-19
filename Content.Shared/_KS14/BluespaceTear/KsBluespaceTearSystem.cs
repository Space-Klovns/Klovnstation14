using Robust.Shared.Timing;

namespace Content.Shared._KS14.BluespaceTear;

/// <summary>
///     Stamps a bluespace tear with when it began. Everything it looks like is the client's
///         (<c>KsBluespaceTearVisualsSystem</c>).
/// </summary>
public sealed partial class KsBluespaceTearSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsBluespaceTearComponent> entity, ref MapInitEvent args)
    {
        entity.Comp.StartTime = _gameTiming.CurTime;
        Dirty(entity);
    }
}
