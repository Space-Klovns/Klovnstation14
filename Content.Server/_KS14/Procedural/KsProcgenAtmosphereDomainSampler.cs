using System.Linq;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

/// <summary>Accumulates gas measurements across native cycles, including a sample that failed its tolerances.</summary>
internal sealed class KsProcgenAtmosphereDomainSampler
{
    private sealed class Domain(KsProcgenBoundGasDomain binding, IReadOnlyList<KsProcgenAtmosphereProfile> profiles)
    {
        public readonly KsProcgenBoundGasDomain Binding = binding;
        public readonly IReadOnlyList<KsProcgenAtmosphereProfile> Profiles = profiles;
        public KsProcgenAtmosphereDomainObservation? Observation;
    }

    private readonly List<Domain> _domains = [];

    public long ProfileCellCount { get; }

    public KsProcgenAtmosphereDomainSampler(KsProcgenGasBindingResult binding)
    {
        foreach (var domain in binding.Domains)
        {
            var profiles = domain.Demands.Select(demand => demand.Profile)
                .Where(profile => profile.Mode != KsProcgenAtmosphereMode.Preserve &&
                    profile.StateRequirement == KsProcgenAtmosphereState.StableAtRest).ToArray();
            if (profiles.Length != 0)
            {
                _domains.Add(new(domain, profiles));
                ProfileCellCount += (long) domain.Cells.Count * profiles.Length;
            }
        }
    }

    public IReadOnlyList<KsProcgenAtmosphereDomainObservation> Snapshot() =>
        _domains.Where(domain => domain.Observation != null).Select(domain => domain.Observation!).ToArray();

    public void Observe(IReadOnlyList<KsProcgenAtmosCellState> actual)
    {
        var cells = actual.ToDictionary(state => state.Cell);
        foreach (var domain in _domains)
        {
            var totalMoles = 0d;
            var pressure = domain.Observation?.PeakPressureErrorKPa ?? 0;
            var temperature = domain.Observation?.PeakTemperatureErrorKelvin;
            var fraction = domain.Observation?.PeakMoleFractionError;
            foreach (var cell in domain.Binding.Cells)
            {
                var state = cells[cell];
                var cellMoles = state.Gases.Sum(amount => (double) amount.Moles);
                totalMoles += cellMoles;
                foreach (var profile in domain.Profiles)
                {
                    var error = KsProcgenOwnedAtmosphereSystem.MeasureDeviation(state, profile, cellMoles);
                    pressure = Math.Max(pressure, error.PressureKPa);
                    if (error.TemperatureKelvin is { } temperatureError)
                        temperature = Math.Max(temperature ?? 0, temperatureError);
                    if (error.MoleFraction is { } fractionError)
                        fraction = Math.Max(fraction ?? 0, fractionError);
                }
            }
            domain.Observation = new(domain.Binding.Id, domain.Binding.Cells.Count, totalMoles, pressure, temperature, fraction);
        }
    }
}
