using Content.Shared._KS14.Integrity;
using Content.Shared.Administration;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     How the admin player list shows a <see cref="KsIntegrityStatus"/>.
/// </summary>
public static class KsIntegrityStatusLook
{
    public static string GetName(KsIntegrityStatus status)
    {
        return Loc.GetString(KsIntegrityStatusNames.Get(status));
    }

    public static Color GetColor(KsIntegrityStatus status)
    {
        return status switch
        {
            KsIntegrityStatus.Flagged => Color.FromHex("#FF2D55"),
            KsIntegrityStatus.Suspicious => Color.FromHex("#FFB020"),
            KsIntegrityStatus.NoResponse => Color.FromHex("#FF8A3D"),
            KsIntegrityStatus.Incomplete => Color.FromHex("#FFE680"),
            KsIntegrityStatus.Clean => Color.FromHex("#4CD964"),
            KsIntegrityStatus.Exempt => Color.FromHex("#5AC8FA"),
            _ => Color.Gray,
        };
    }

    /// <summary>
    ///     What was found on the player's client, as a line to end their row's tooltip with. Empty if nothing was.
    /// </summary>
    public static string GetTooltipSuffix(PlayerInfo player)
    {
        return player.KsIntegrityEvidence.Length == 0
            ? string.Empty
            : "\n" + Loc.GetString("ks-integrity-player-tab-evidence", ("evidence", player.KsIntegrityEvidence));
    }
}
