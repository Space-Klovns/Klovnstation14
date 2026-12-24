using Content.Shared.Body;
using Content.Shared.Chat;

namespace Content.Shared._KS14.Klovnmed.Emotes;

public sealed partial class KsOrganEmoteBlockerSystem : EntitySystem
{
    [Dependency] private EntityQuery<BodyComponent> _bodyQuery = default!;

    [SubscribeLocalEvent]
    private void OnBeforeEmote(Entity<KsOrganEmoteBlockerComponent> entity, ref BeforeEmoteEvent args)
    {
        if (entity.Comp.RequiredOrganCategory is not { } requiredCategory ||
            !entity.Comp.BlockedCategories.Contains(args.Emote.Category) && !entity.Comp.BlockedEmotes.Contains(args.Emote.ID))
            return;

        if (_bodyQuery.TryComp(entity.Owner, out var bodyComponent) &&
            !bodyComponent.PresentOrganCategories.ContainsKey(requiredCategory))
            args.Cancel();
    }
}
