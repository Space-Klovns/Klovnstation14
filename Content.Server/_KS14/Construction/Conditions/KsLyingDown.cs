using Content.Shared.Construction;
using Content.Shared.Examine;
using Content.Shared.Standing;

namespace Content.Server._KS14.Construction.Conditions;

/// <summary>
///     The entity is lying down, or prone, as a patient must be for surgery.
/// </summary>
[DataDefinition]
public sealed partial class KsLyingDown : IGraphCondition
{
    [DataField]
    public LocId Message = "ks-construction-condition-lying-down";

    public bool Condition(EntityUid uid, IEntityManager entityManager)
    {
        return entityManager.System<StandingStateSystem>().IsDown(uid);
    }

    public bool DoExamine(ExaminedEvent args)
    {
        if (Condition(args.Examined, IoCManager.Resolve<IEntityManager>()))
            return false;

        args.PushMarkup(Loc.GetString(Message, ("target", args.Examined)));
        return true;
    }

    public IEnumerable<ConstructionGuideEntry> GenerateGuideEntry()
    {
        yield return new ConstructionGuideEntry
        {
            Localization = Message,
        };
    }
}
