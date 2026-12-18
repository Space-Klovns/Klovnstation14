namespace Content.Client._KS14.Administration.AdminMenu.Bans;

/// <summary>
///     The widths of the Bans page's columns, in virtual pixels. The header and every row use the same ones so the columns
///         line up. The fixed ones fit their widest content; a text column shares what is left by ratio and elides its text when the
///         window is narrow, showing the whole text as a tooltip.
/// </summary>
public static class KsAdminBanWidths
{
    public const float Id = 52f;
    public const float Banned = 84f;
    public const float Expires = 96f;
    public const float Round = 52f;
    public const float Actions = 5 * 26f;

    public const float Separation = 4f;

    // The text columns' shares of what the fixed ones leave.
    public const float PlayerRatio = 3f;
    public const float ReasonRatio = 5f;
    public const float AdminRatio = 2f;
    public const float PardonedRatio = 2f;
}
