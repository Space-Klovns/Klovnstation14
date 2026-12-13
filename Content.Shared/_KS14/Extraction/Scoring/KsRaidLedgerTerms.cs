namespace Content.Shared._KS14.Extraction.Scoring;

/// <summary>
///     What the scrip ledger in use charges and pays, as the ledger's owner announces it: the toll gates take the key,
///         the sell hatches the key and the rate. None (both null) while there is no ledger, and what takes the terms is
///         shut.
/// </summary>
/// <param name="PointsType">The key of the scrip on a contractor's body.</param>
/// <param name="SellRate">The fraction of an item's price a hatch pays.</param>
public readonly record struct KsRaidLedgerTerms(string? PointsType, float? SellRate);
