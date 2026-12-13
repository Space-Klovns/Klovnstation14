using Content.Shared.Construction;
using Content.Shared.Examine;
using Content.Shared.Standing;

namespace Content.Server._KS14.Construction.Conditions;

/// <summary>
///     Whether the entity lies on the floor, or on a table or bed: surgery doesn't start on someone standing.
/// </summary>
[DataDefinition]
public sealed partial class KsLyingDown : IGraphCondition
{
    public bool Condition(EntityUid uid, IEntityManager entityManager)
    {
        return entityManager.System<StandingStateSystem>().IsDown(uid);
    }

    public bool DoExamine(ExaminedEvent args)
    {
        if (Condition(args.Examined, IoCManager.Resolve<IEntityManager>()))
            return false;

        args.PushMarkup(Loc.GetString("ks-construction-examine-condition-lying-down"));
        return true;
    }

    private static readonly IEnumerable<ConstructionGuideEntry> EmptyGuideEntry = [];
    public IEnumerable<ConstructionGuideEntry> GenerateGuideEntry() => EmptyGuideEntry;
}
