using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood;

[Serializable, NetSerializable]
public enum KsFloodUiKey : byte
{
    Hive,
}

[Serializable, NetSerializable]
public sealed class KsFloodDirectiveMessage(string text) : BoundUserInterfaceMessage
{
    public const int MaxLength = 160;
    public string Text = text;
}

[Serializable, NetSerializable]
public sealed class KsFloodReportMessage(
    int infected, int growing, int living, int units, int infectors, int biomass, int stage, string directive) : BoundUserInterfaceMessage
{
    public int Infected = infected;
    public int Growing = growing;
    public int Living = living;
    public int Units = units;
    public int Infectors = infectors;
    public int Biomass = biomass;
    public int Stage = stage;
    public string Directive = directive;
}
