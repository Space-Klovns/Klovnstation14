using Content.Client.Administration.UI.Tabs.PlayerTab;
using Content.Shared.Administration;

namespace Content.Client._KS14.Administration.AdminMenu.Players;

/// <summary>
///     A row of the Players page. It is the stock row's data, so the admin UI controller's click handler (left click opens
///         View Variables, right click the verb menu) takes it without knowing it is not the stock tab's.
/// </summary>
public sealed record KsAdminPlayerListData(PlayerInfo Info, string FilteringString) : PlayerListData(Info, FilteringString);
