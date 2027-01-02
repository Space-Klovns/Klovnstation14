using System.Linq;
using Content.Shared.Chemistry.Reaction;

namespace Content.Client.Guidebook.Controls;

/// <summary>
///     Says which reagents stop a reaction.
/// </summary>
public sealed partial class GuideReagentReaction
{
    /// <summary>
    ///     <paramref name="text"/>, with a line for each reagent that stops the reaction.
    /// </summary>
    private string KsWithInhibitors(string text, ReactionPrototype? prototype)
    {
        if (prototype is not { KsInhibitors.Count: > 0 })
            return text;

        // As for pipe reactions: a long line that doesn't wrap pushes the columns out of the card.
        MixLabel.MaxWidth = KsFluidConditionsMaxWidth;

        var lines = prototype.KsInhibitors
            .Select(inhibitor => _protoMan.Index(inhibitor).LocalizedName)
            .Order()
            .Select(name => Loc.GetString("ks-guidebook-reaction-inhibitor", ("reagent", name)));
        return string.Join('\n', lines.Prepend(text));
    }
}
