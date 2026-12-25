using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// The state of the hive, as its members know it.
/// </summary>
[Serializable, NetSerializable]
public record struct KsFloodHiveReport
{
    /// <summary>Hosts converted so far this round.</summary>
    public int Infected;

    /// <summary>Growths that will release a carrier.</summary>
    public int Growing;

    /// <summary>Every living member, players included.</summary>
    public int Living;

    /// <summary>Living members other than infectors that no player controls.</summary>
    public int Units;

    /// <summary>Living infectors that no player controls.</summary>
    public int Infectors;

    /// <summary>The cap that applies to <see cref="Units"/> and <see cref="Infectors"/> separately.</summary>
    public int PopulationCap;

    /// <summary>Carpet tiles.</summary>
    public int Biomass;

    /// <summary>The highest infestation stage reached.</summary>
    public int Stage;

    /// <summary>The floor tiles that reach the next stage, or zero at the final stage.</summary>
    public int NextStageCarpet;

    /// <summary>The infected hosts that reach the next stage instead, or zero at the final stage.</summary>
    public int NextStageInfections;

    /// <summary>The overseer's directive, or empty when none was set.</summary>
    public string Directive;

    /// <summary>The least time between two changes of <see cref="Directive"/>.</summary>
    public TimeSpan DirectiveCooldown;
}
