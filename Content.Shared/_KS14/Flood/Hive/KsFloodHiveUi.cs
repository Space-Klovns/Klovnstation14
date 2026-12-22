using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// UI key of the hive window.
/// </summary>
[Serializable, NetSerializable]
public enum KsFloodUiKey : byte
{
    Hive,
}

/// <summary>
/// Sent by a hive panel that has just opened, so that it is not blank until the next count of the hive.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsFloodReportRequestMessage : BoundUserInterfaceMessage;

/// <summary>
/// Sent by an overseer's hive panel to replace the directive every member reads.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsFloodDirectiveMessage(string text) : BoundUserInterfaceMessage
{
    /// <summary>
    /// The longest directive the server accepts, in characters.
    /// </summary>
    public const int MaxLength = 160;
    /// <summary>
    /// The directive the player typed.
    /// </summary>
    public string Text = text;
}

/// <summary>
/// The state of the hive, sent to one viewer of the hive panel. A BUI state would also reach other players who
/// can see the viewer's body.
/// </summary>
[Serializable, NetSerializable]
public sealed class KsFloodReportMessage : BoundUserInterfaceMessage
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
    public string Directive = string.Empty;
}
