using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Extraction;

/// <summary>
///     Standing on the deploy pad until it sends the user into the open raid.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidDeployDoAfterEvent : SimpleDoAfterEvent;

/// <summary>
///     Holding on to an extraction point until it pulls the user out of the raid.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class KsRaidExtractDoAfterEvent : SimpleDoAfterEvent;
