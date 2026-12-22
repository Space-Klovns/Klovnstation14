using Content.Shared._KS14.Minigames.Modifiers;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Eui;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Minigames;

/// <summary>Sent by a ghost's HUD to open the minigames window.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigamesOpenRequestEvent : EntityEventArgs;

/// <summary>Server to client: the last action was refused.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigamesRefusedMessage(KsPopupPayload reason) : EuiMessageBase
{
    public KsPopupPayload Reason = reason;
}

[Serializable, NetSerializable]
public sealed class KsMinigamesCreateMessage(ProtoId<KsMinigamePrototype> type) : EuiMessageBase
{
    public ProtoId<KsMinigamePrototype> Type = type;
}

[Serializable, NetSerializable]
public sealed class KsMinigamesJoinMessage(int lobbyId) : EuiMessageBase
{
    public int LobbyId = lobbyId;
}

[Serializable, NetSerializable]
public sealed class KsMinigamesLeaveMessage : EuiMessageBase;

[Serializable, NetSerializable]
public sealed class KsMinigamesSetLockedMessage(bool locked) : EuiMessageBase
{
    public bool Locked = locked;
}

[Serializable, NetSerializable]
public sealed class KsMinigamesKickMessage(NetUserId user) : EuiMessageBase
{
    public NetUserId User = user;
}

[Serializable, NetSerializable]
public sealed class KsMinigamesTransferHostMessage(NetUserId user) : EuiMessageBase
{
    public NetUserId User = user;
}

[Serializable, NetSerializable]
public sealed class KsMinigamesStartMessage : EuiMessageBase;

/// <summary>Sets the sender's own readiness to start; ignored outside the gathering phase.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigamesSetReadyMessage(bool ready) : EuiMessageBase
{
    public bool Ready = ready;
}

/// <summary>Sets a host-scope option; a null value means random.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigamesSetSettingMessage(string optionId, string? value) : EuiMessageBase
{
    public string OptionId = optionId;
    public string? Value = value;
}

/// <summary>Sets the sender's own player-scope option; a null value means random.</summary>
[Serializable, NetSerializable]
public sealed class KsMinigamesSetChoiceMessage(string optionId, string? value) : EuiMessageBase
{
    public string OptionId = optionId;
    public string? Value = value;
}

/// <summary>Selects, updates or clears a modifier; Value is the slider position (ignored for a toggle).</summary>
[Serializable, NetSerializable]
public sealed class KsMinigamesSetModifierMessage(
    ProtoId<KsMinigameModifierPrototype> modifier,
    bool selected,
    float value) : EuiMessageBase
{
    public ProtoId<KsMinigameModifierPrototype> Modifier = modifier;
    public bool Selected = selected;
    public float Value = value;
}

[Serializable, NetSerializable]
public sealed class KsMinigamesAdminCloseMessage(int lobbyId) : EuiMessageBase
{
    public int LobbyId = lobbyId;
}
