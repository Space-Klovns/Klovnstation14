using Content.Shared.Examine;

namespace Content.Shared._KS14.Examine;

/// <summary>
///     Pushes the lines of <see cref="KsExamineTextComponent"/>.
/// </summary>
public sealed partial class KsExamineTextSystem : EntitySystem
{
    [SubscribeLocalEvent]
    private void OnExamined(Entity<KsExamineTextComponent> entity, ref ExaminedEvent args)
    {
        for (var i = 0; i < entity.Comp.Texts.Count; i++)
        {
            var text = entity.Comp.Texts[i];
            if (text.RequiresDetailsRange && !args.IsInDetailsRange)
                continue;

            // Groups of one priority are sorted by name, so the number in it keeps the listed order.
            using (args.PushKsGroup($"{nameof(KsExamineTextComponent)}{i:D3}", text.Priority))
            {
                args.PushMarkup(Loc.GetString(text.Text));
            }
        }
    }
}
