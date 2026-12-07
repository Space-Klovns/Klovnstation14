using System.Linq;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

/// <summary>Bounded utility form values; the normal profile validators retain semantic authority.</summary>
[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeUtilityValues
{
    public const string AtmosphereId = "EditorAtmosphere";
    public const string ElectricalId = "EditorElectrical";
    public const string ElectricalBaseId = "EditorElectricalBase";
    public const int MaximumGases = 32;
    [DataField] public bool CustomAtmosphere;
    [DataField] public bool Vacuum;
    [DataField] public float TemperatureKelvin = 293.15f;
    [DataField] public float PressureKPa = 101.325f;
    [DataField] public Dictionary<string, float> Fractions = new(StringComparer.Ordinal) { ["Oxygen"] = 0.21f, ["Nitrogen"] = 0.79f };
    [DataField] public bool StableGas;
    [DataField] public int GasObservationTicks = 60;
    [DataField] public bool CustomElectrical;
    [DataField] public float DemandMargin = 0.2f;
    [DataField] public bool OperatingPower;
    [DataField] public int StartupTicks = 30;
    [DataField] public int PowerObservationTicks = 60;
    [DataField] public bool OverrideCharge;
    [DataField] public float InitialChargeFraction = 1f;
    [DataField] public bool AllowBatteryOnly;

    public KsProcgenThemeUtilityValues Copy() => new()
    {
        CustomAtmosphere = CustomAtmosphere, Vacuum = Vacuum, TemperatureKelvin = TemperatureKelvin,
        PressureKPa = PressureKPa, Fractions = Fractions is { Count: <= MaximumGases } ? new(Fractions, StringComparer.Ordinal) : null!,
        StableGas = StableGas, GasObservationTicks = GasObservationTicks, CustomElectrical = CustomElectrical,
        DemandMargin = DemandMargin, OperatingPower = OperatingPower, StartupTicks = StartupTicks,
        PowerObservationTicks = PowerObservationTicks, OverrideCharge = OverrideCharge,
        InitialChargeFraction = InitialChargeFraction, AllowBatteryOnly = AllowBatteryOnly,
    };

    public bool SameValues(KsProcgenThemeUtilityValues? other) => other != null &&
        CustomAtmosphere == other.CustomAtmosphere && Vacuum == other.Vacuum && TemperatureKelvin.Equals(other.TemperatureKelvin) &&
        PressureKPa.Equals(other.PressureKPa) && StableGas == other.StableGas && GasObservationTicks == other.GasObservationTicks &&
        CustomElectrical == other.CustomElectrical && DemandMargin.Equals(other.DemandMargin) && OperatingPower == other.OperatingPower &&
        StartupTicks == other.StartupTicks && PowerObservationTicks == other.PowerObservationTicks &&
        OverrideCharge == other.OverrideCharge && InitialChargeFraction.Equals(other.InitialChargeFraction) && AllowBatteryOnly == other.AllowBatteryOnly &&
        Fractions is { Count: <= MaximumGases } && other.Fractions is { Count: <= MaximumGases } &&
        Fractions.Count == other.Fractions.Count && Fractions.All(pair => other.Fractions.TryGetValue(pair.Key, out var value) && pair.Value.Equals(value));

    public bool ValidFields() => float.IsFinite(TemperatureKelvin) && TemperatureKelvin >= Atmospherics.TCMB && TemperatureKelvin <= Atmospherics.Tmax &&
        float.IsFinite(PressureKPa) && PressureKPa > 0f && Fractions is { Count: <= MaximumGases } &&
        Fractions.All(pair => KsProcgenAreaNormalizer.ValidId(pair.Key) && float.IsFinite(pair.Value) && pair.Value is >= 0f and <= 1f) &&
        GasObservationTicks is >= 1 and <= KsProcgenAtmosphereProfiles.MaximumObservationTicks &&
        float.IsFinite(DemandMargin) && DemandMargin is >= 0f and <= 10f && StartupTicks is >= 0 and <= 3600 &&
        PowerObservationTicks is >= 1 and <= 3600 && float.IsFinite(InitialChargeFraction) && InitialChargeFraction is >= 0f and <= 1f;

    public bool TryBuild(IPrototypeManager manager, Guid documentId, int revision, string electricalBase,
        out KsProcgenUtilityDraft? draft, out KsProcgenIssue? issue,
        KsProcgenElectricalProfile? capturedBase = null, bool retainBase = true)
    {
        draft = null; issue = null;
        if (!ValidFields()) { issue = new("InvalidThemeUtilityValues", "Utility form numbers and mixtures must be finite and bounded."); return false; }
        var spec = new KsProcgenUtilityDraftSpec { DocumentId = documentId.ToString("N"), Revision = revision };
        if (CustomAtmosphere)
            spec.Atmosphere.Add(AtmosphereId, new()
            {
                Mode = Vacuum ? KsProcgenAtmosphereMode.Vacuum : KsProcgenAtmosphereMode.Fill,
                TemperatureKelvin = TemperatureKelvin, PressureKPa = Vacuum ? 0f : PressureKPa,
                MoleFractions = Vacuum ? new(StringComparer.Ordinal) : new(Fractions, StringComparer.Ordinal),
                StateRequirement = StableGas ? KsProcgenAtmosphereState.StableAtRest : KsProcgenAtmosphereState.InitialOnly,
                ObservationTicks = StableGas ? GasObservationTicks : 0,
            });
        if (CustomElectrical)
        {
            var baseline = capturedBase;
            if (baseline == null && !KsProcgenElectricalProfiles.TryResolve(manager, electricalBase, out baseline, out issue)) return false;
            if (retainBase) spec.Electrical.Add(ElectricalBaseId, baseline!.CopySpec());
            var power = baseline!.CopySpec();
            power.DemandMargin = DemandMargin;
            power.SupplyRequirement = OperatingPower ? KsProcgenElectricalSupply.Operational : KsProcgenElectricalSupply.WiredOnly;
            power.StartupTicks = StartupTicks; power.ObservationTicks = PowerObservationTicks;
            if (OverrideCharge) power.InitialChargeFraction = InitialChargeFraction;
            power.AllowBatteryOnly = AllowBatteryOnly;
            spec.Electrical.Add(ElectricalId, power);
        }
        return KsProcgenUtilityDraft.TrySnapshot(spec, id => manager.HasIndex<GasPrototype>(id),
            id => manager.HasIndex<EntityPrototype>(id), out draft, out issue);
    }
}
