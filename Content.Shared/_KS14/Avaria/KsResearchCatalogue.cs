using Content.Shared.Research.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Avaria;

[Serializable, NetSerializable]
public enum KsResearchCatalogueUiKey : byte { Key }

[Serializable, NetSerializable]
public sealed class KsResearchCatalogueState(int points, bool connected, List<ProtoId<TechnologyPrototype>> technologies) : BoundUserInterfaceState
{
    public int Points = points;
    public bool Connected = connected;
    public List<ProtoId<TechnologyPrototype>> Technologies = technologies;
}

[Serializable, NetSerializable]
public sealed class KsResearchPurchaseMessage(ProtoId<TechnologyPrototype> technology) : BoundUserInterfaceMessage
{
    public ProtoId<TechnologyPrototype> Technology = technology;
}
