using Content.Shared._KS14.Burning;
using Content.Shared.Administration;
using Content.Shared.CCVar.CVarAccess;
using Robust.Shared.Configuration;

namespace Content.Shared._KS14.CCVar;

public sealed partial class KsCCVars
{
    /// <summary>
    ///     Fire stacks that splashes have to take off an item that catches fire before it goes out, counted as they would
    ///         be off a burning mob. 0 puts it out at any splash. Copied into
    ///         <see cref="KsItemBurningComponent.ExtinguishStacks"/> on catching fire, so items already burning keep theirs.
    /// </summary>
    [CVarControl(AdminFlags.Fun)]
    public static readonly CVarDef<float> BurningItemExtinguishStacks =
        CVarDef.Create("klovn.burning.item_extinguish_stacks", 0f, CVar.SERVER | CVar.REPLICATED);
}
