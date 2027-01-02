using Content.Shared._KS14.PopupLocalization;

namespace Content.Shared.DeviceLinking.Events;

public sealed partial class LinkAttemptEvent
{
    /// <summary>
    ///     Shown to the user in place of the general refusal, if whatever cancels the link sets it.
    /// </summary>
    public KsPopupMessage? KsRefusalReason;
}
