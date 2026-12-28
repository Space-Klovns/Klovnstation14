using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Popups;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.WordFilter;

/// <summary>
///     Checks free text a player types outside chat (names, paper, announcements, labels...) against the
///         <see cref="WordFilterCategory.Prohibited"/> filters.
/// </summary>
/// <remarks>
///     Call it from the handler that accepts the text, so the server enforces it whatever the client sends.
///         The filters are prototypes and the cvar is replicated, so a predicted handler agrees on the client.
/// </remarks>
public sealed partial class WordFilterSystem
{
    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;

    /// <summary>
    ///     The longest text read at all: past what any window or paper takes. The handlers check their own limits after this.
    /// </summary>
    public const int MaxInputLength = 15000;

    private static readonly LocId InputProhibitedMessage = "ks-word-filter-input-prohibited";

    /// <returns>True if the word filter is on and any of the texts contains a prohibited word.</returns>
    public bool ContainsProhibited(params string?[] texts)
    {
        if (!_configurationManager.GetCVar(KsCCVars.WordFilterEnabled))
            return false;

        foreach (var text in texts)
        {
            if (text != null && AnyFilterMatches(text, WordFilterCategory.Prohibited))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Rejects player input containing a prohibited word, telling the player why, or longer than
    ///         <see cref="MaxInputLength"/>.
    /// </summary>
    /// <param name="userUid">Who typed it. Gets the popup; null for no popup.</param>
    /// <returns>True if the input must be rejected.</returns>
    public bool RejectProhibitedInput(EntityUid? userUid, params string?[] texts)
    {
        foreach (var text in texts)
        {
            if (text?.Length > MaxInputLength)
                return true;
        }

        if (!ContainsProhibited(texts))
            return false;

        if (userUid is { } uid && Exists(uid))
            _popupSystem.PopupEntity(KsPopupMessage.Create(InputProhibitedMessage), uid, uid, type: PopupType.MediumCaution);

        return true;
    }
}
