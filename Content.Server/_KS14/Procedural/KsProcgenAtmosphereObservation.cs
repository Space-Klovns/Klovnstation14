using Content.Shared._KS14.Procedural;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenAtmosphereObservationPlan(int RequiredTicks, int InitialCycle,
    Func<int?> ReadCycle, Func<string?> VerifyCycle, string? PreparationIssue = null,
    KsProcgenAtmosphereDomainSampler? DomainSampler = null);

internal sealed record KsProcgenAtmosphereObservation(int RequiredTicks, int ObservedTicks, int Cycles, string? IssueCode,
    IReadOnlyList<KsProcgenAtmosphereDomainObservation>? Domains = null);

/// <summary>One native observation window. The caller owns the running map and must sample every tick.</summary>
internal sealed class KsProcgenAtmosphereObservationRun(KsProcgenAtmosphereObservationPlan plan, GameTick startedAt)
{
    private const int CycleDeadlineAllowance = 240;
    private int _cycle = plan.InitialCycle;
    private int _samples;
    public int VerifiedCycles => _samples;

    public KsProcgenAtmosphereObservation? Observe(GameTick tick)
    {
        if (plan.PreparationIssue is { } preparationIssue)
            return new(plan.RequiredTicks, 0, 0, preparationIssue);

        var elapsed = (int) (tick.Value - startedAt.Value);
        if (plan.ReadCycle() is not { } cycle)
            return Finish("HostedGasSimulationUnavailable");
        if (cycle == _cycle)
            return elapsed >= plan.RequiredTicks + CycleDeadlineAllowance ? Finish("HostedGasObservationTimeout") : null;
        if (cycle - _cycle != 1)
            return Finish("HostedGasObservationDiscontinuity");

        if (plan.VerifyCycle() is { } issue)
            return Finish(issue);

        _cycle = cycle;
        _samples++;
        return elapsed >= plan.RequiredTicks ? Finish(null) : null;

        KsProcgenAtmosphereObservation Finish(string? code) =>
            new(plan.RequiredTicks, elapsed, _samples, code, plan.DomainSampler?.Snapshot());
    }
}
