using Content.Shared._KS14.Extraction.Missions.Bounties;

namespace Content.Client._KS14.Extraction.Missions;

/// <summary>
///     The client's end of the sell-item bounties: the shared bonus handler, so the sale the client predicts and the
///         bonus the hatch's window shows are what the server pays. Claiming is the server's alone.
/// </summary>
public sealed partial class KsRaidSellBountySystem : SharedKsRaidSellBountySystem;
