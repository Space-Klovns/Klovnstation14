using Content.Shared._KS14.Extraction.Scoring;
using Robust.Client.UserInterface;

namespace Content.Client._KS14.Extraction.Scoring;

/// <summary>
///     The client's end of the hatch's sell window. No window yet: <see cref="Sell"/> is what the window will call.
///         The hatch's rate, the loot stamps and the scrip balance are component state the client already has, so there
///         is no BUI state to receive.
/// </summary>
public sealed class KsRaidSellPointBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    /// <summary>
    ///     Asks the hatch to buy these items. Predicted: the shared handler runs here too, so the sale shows at
    ///         once. The server checks every item again.
    /// </summary>
    public void Sell(IReadOnlyList<EntityUid> items)
    {
        var netEntities = new List<NetEntity>(items.Count);
        foreach (var itemUid in items)
        {
            netEntities.Add(EntMan.GetNetEntity(itemUid));
        }

        SendPredictedMessage(new KsRaidSellPointSellMessage(netEntities));
    }
}
