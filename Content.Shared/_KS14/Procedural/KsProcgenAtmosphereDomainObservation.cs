using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural;

/// <summary>Latest total moles and peak absolute per-tile errors measured during a native observation.</summary>
[Serializable, NetSerializable]
public sealed record KsProcgenAtmosphereDomainObservation(string DomainId, int Cells, double TotalMoles,
    double PeakPressureErrorKPa, double? PeakTemperatureErrorKelvin, double? PeakMoleFractionError);
