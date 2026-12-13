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
}
