using Content.Shared.Verbs;

namespace Content.Client.Verbs.UI;

public sealed partial class VerbMenuUIController
{
    /// <summary>
    ///     Gives a category the icon its verbs ask for (<see cref="Verb.KsCategoryIconEntity"/>), if any does.
    /// </summary>
    private void KsSetCategoryIcon(VerbMenuElement element, List<Verb> verbs)
    {
        foreach (var verb in verbs)
        {
            if (!EntityManager.TryGetEntity(verb.KsCategoryIconEntity, out var iconUid))
                continue;

            element.KsSetIconEntity(iconUid.Value);
            return;
        }
    }
}
