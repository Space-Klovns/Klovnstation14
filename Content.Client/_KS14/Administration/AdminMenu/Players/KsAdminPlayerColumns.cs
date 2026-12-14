using Content.Shared.Administration;

namespace Content.Client._KS14.Administration.AdminMenu.Players;

/// <summary>
///     The columns of the Players page that depend on the admin's flags. A column the admin may not read is absent, and the
///         server does not send its data either.
/// </summary>
[Flags]
public enum KsAdminPlayerColumns : byte
{
    None = 0,
    Notes = 1 << 0,
    Bans = 1 << 1,
    Address = 1 << 2,
}

public static class KsAdminPlayerColumnsExtensions
{
    /// <summary>
    ///     The optional columns for an admin holding <paramref name="flags"/>: notes for ViewNotes, bans for Ban, the address
    ///         for Pii only.
    /// </summary>
    public static KsAdminPlayerColumns ColumnsFor(AdminFlags flags)
    {
        var columns = KsAdminPlayerColumns.None;
        if ((flags & AdminFlags.ViewNotes) != 0)
            columns |= KsAdminPlayerColumns.Notes;

        if ((flags & AdminFlags.Ban) != 0)
            columns |= KsAdminPlayerColumns.Bans;

        if ((flags & AdminFlags.Pii) != 0)
            columns |= KsAdminPlayerColumns.Address;

        return columns;
    }
}

/// <summary>
///     The widths of the Players page's fixed columns, in virtual pixels. The header and every row use the same ones so the
///         columns line up; the text columns share what is left by ratio.
/// </summary>
public static class KsAdminPlayerWidths
{
    public const float FirstSeen = 84f;
    public const float Connected = 80f;
    public const float Shared = 22f;
    public const float Notes = 56f;
    public const float Bans = 56f;
    public const float Address = 116f;
    public const float Links = 6 * 26f;

    public const float Separation = 4f;

    // The text columns' shares of what the fixed ones leave.
    public const float UsernameRatio = 2.8f;
    public const float CharacterRatio = 2.8f;
    public const float JobRatio = 2f;
    public const float RoleRatio = 2f;
    public const float PlaytimeRatio = 1.5f;
}
