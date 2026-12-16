using Content.Shared.Lathe.Prototypes;
using Content.Shared.Research.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Avaria;

/// <summary>Recipes made available to a compatible lathe while this chip is inserted.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class KsAccessChipComponent : Component
{
    [DataField, AutoNetworkedField] public List<ProtoId<LatheRecipePrototype>> Recipes = new();
    [DataField, AutoNetworkedField] public List<ProtoId<LatheRecipePackPrototype>> Packs = new();
}
