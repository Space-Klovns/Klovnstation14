using Robust.Shared.Localization;

namespace Content.Client._KS14.Tgui.Windows.Fence;

/// <summary>
///     The scrip texts of the sell hatch window, in one place so the window and its rows word an amount alike.
/// </summary>
public static class KsSellHatchText
{
    /// <summary>
    ///     The currency's name for an amount, in the player's language.
    /// </summary>
    public static string Currency(int scrip)
    {
        return Loc().GetString("ks-extraction-fence-currency", ("amount", scrip));
    }

    /// <summary>
    ///     An amount with its currency, as the hatch writes a price.
    /// </summary>
    public static string FormatScrip(int scrip)
    {
        return Loc().GetString("ks-tgui-fence-hatch-price", ("scrip", scrip), ("currency", Currency(scrip)));
    }

    /// <summary>
    ///     How many items a sale takes and what it pays.
    /// </summary>
    public static string Summary(int itemCount, int scrip)
    {
        return Loc().GetString("ks-tgui-fence-hatch-summary",
            ("count", itemCount),
            ("scrip", scrip),
            ("currency", Currency(scrip)));
    }

    private static ILocalizationManager Loc()
    {
        return IoCManager.Resolve<ILocalizationManager>();
    }
}
