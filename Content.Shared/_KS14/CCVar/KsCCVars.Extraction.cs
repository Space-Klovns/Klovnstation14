using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     The new-life rule of extraction: what a raid body carried or wore, when it held it last, is stamped to its
    ///         player, and their next body can't take it back or strip it from another of theirs. Off: nothing is
    ///         stamped and nothing is refused (bodies are still claimed, and scored). Shared, as refusals are predicted.
    /// </summary>
    public static readonly CVarDef<bool> ExtractionNewLifeRule =
        CVarDef.Create("klovn.extraction.new_life_rule", true, CVar.SERVER | CVar.REPLICATED);

    /// <summary>
    ///     What the harm raid NPCs take is multiplied by; each NPC may scale it further (<c>KsRaidNpcDamage</c>'s
    ///         <c>multiplier</c>). 1 leaves damage as it is. Replicated, as damage is predicted.
    /// </summary>
    public static readonly CVarDef<float> ExtractionNpcDamageMultiplier =
        CVarDef.Create("klovn.extraction.npc_damage_multiplier", 1.8f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>
    ///     How close, in tiles, a contractor in a raid must come to an extraction point to find it: what it is, where
    ///         it is, and whether it works, appear on their exfil panel. Read by the server only.
    /// </summary>
    public static readonly CVarDef<float> ExtractionExfilDiscoveryRange =
        CVarDef.Create("klovn.extraction.exfil_discovery_range", 12f, CVar.SERVERONLY);

    /// <summary>
    ///     Show the time until the damping pulse on the folded exfil panel. Read by the client UI only, which shows or
    ///         hides it live when it changes.
    /// </summary>
    public static readonly CVarDef<bool> ExtractionHudPulseTimer =
        CVarDef.Create("klovn.hud.extraction_pulse_timer", true, CVar.CLIENTONLY | CVar.ARCHIVE);
}
