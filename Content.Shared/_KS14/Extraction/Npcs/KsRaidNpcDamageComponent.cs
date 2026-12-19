using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Npcs;

/// <summary>
///     A raid NPC: the harm it takes is multiplied by <see cref="Content.Shared._KS14.CCVar.KsCCVars.ExtractionNpcDamageMultiplier"/>,
///         then by its own <see cref="Multiplier"/>. Added to every NPC the raid brings in; a prototype sets it itself
///         only to change <see cref="Multiplier"/>.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(KsRaidNpcDamageSystem))]
public sealed partial class KsRaidNpcDamageComponent : Component
{
    /// <summary>
    ///     This NPC's own factor on top of the server-wide one: above 1 for the frailer, below for the tougher.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float Multiplier = 1f;
}
