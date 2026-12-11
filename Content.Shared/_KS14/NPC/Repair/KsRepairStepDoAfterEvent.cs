using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.NPC.Repair;

/// <summary>
///     A repair crew NPC finished (or was stopped in) one act of its repair job: a switch thrown, a breaker closed, a cable
///         mended. Handled on the NPC itself.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRepairStepDoAfterEvent : SimpleDoAfterEvent
{
}
