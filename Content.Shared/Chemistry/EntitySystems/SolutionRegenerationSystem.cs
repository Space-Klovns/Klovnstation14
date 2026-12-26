using Content.Shared._KS14.Timing; // KS14
using Robust.Shared.Network; // KS14
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.FixedPoint;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Shared.Chemistry.EntitySystems;

public sealed partial class SolutionRegenerationSystem : EntitySystem
{
    [Dependency] private SharedSolutionContainerSystem _solutionContainer = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _netManager = default!; // KS14

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<SolutionRegenerationComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<SolutionRegenerationComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextRegenTime = _timing.CurTime + ent.Comp.Duration;

        Dirty(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // TODO: SolutionRegenerationComponent on Solution Entities!
        var query = EntityQueryEnumerator<SolutionRegenerationComponent, SolutionComponent>();
        while (query.MoveNext(out var uid, out var regen, out var solution))
        {
            // timer ignores if its full, it's just a fixed cycle
            // KS14 start: not dirtied, the client works the schedule out for itself
            if (!KsSchedule.TryAdvance(ref regen.NextRegenTime, regen.Duration, _timing, _netManager.IsClient && !IsClientSide(uid)))
                continue;
            // KS14 end
            var amount = FixedPoint2.Min(solution.Solution.AvailableVolume, regen.Generated.Volume);
            if (amount <= FixedPoint2.Zero)
                continue;

            // Don't bother cloning and splitting if adding the whole thing
            var generated = amount == regen.Generated.Volume
                ? regen.Generated
                : regen.Generated.Clone().SplitSolution(amount);

            _solutionContainer.TryAddSolution((uid, solution), generated);
        }
    }
}
