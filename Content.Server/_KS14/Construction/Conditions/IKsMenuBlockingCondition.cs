using Content.Shared._KS14.PopupLocalization;

namespace Content.Server._KS14.Construction.Conditions;

/// <summary>
///     A construction condition that doesn't hide its edge from the surgery menu when it fails, as clothing over the
///         part: the edge still shows, and picking it says what is wrong instead.
/// </summary>
public interface IKsMenuBlockingCondition
{
    /// <summary>
    ///     What to tell whoever picks the edge, if the condition fails for <paramref name="uid"/>.
    /// </summary>
    bool TryGetBlockedPopup(EntityUid uid, IEntityManager entityManager, out KsPopupMessage popup);
}
