using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

[Serializable, NetSerializable]
public enum KsProcgenThemeSourceKind : byte { Content, Utility }

[Serializable, NetSerializable]
public sealed class KsProcgenThemeSourceState : EuiStateBase
{
    public Guid ViewId;
    public int ViewRevision;
    public Guid AcknowledgedOperation;
    public string Key = string.Empty;
    public string DocumentId = string.Empty;
    public int Revision;
    public int SchemaVersion;
    public KsProcgenThemeSourceKind Kind;
    public int Page;
    public int Pages = 1;
    public string Text = string.Empty;
    public bool HasOriginalText;
    public string IntegrityIssue = string.Empty;
    public string AuthoringIssue = string.Empty;
    public string SourceSha256 = string.Empty;
    public string CanonicalSha256 = string.Empty;
    public string RequestIssue = string.Empty;
    public KsProcgenElectricalBaseOrigin ElectricalBaseOrigin;
    public bool LegacyRecoveryApplicable;
    public bool CanRecover;
    public bool RecoveryOpened;
    public string RecoveryIssue = string.Empty;
}

/// <summary>Read-only navigation against one captured source record; never an editing/apply request.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenThemeSourceNavigate : EuiMessageBase
{
    public Guid ViewId;
    public int ExpectedRevision;
    public Guid OperationId;
    public KsProcgenThemeSourceKind Kind;
    public int Page;
}

/// <summary>Open the theme editor's server-selected saved source, preserving unsaved draft fields.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenThemeSourceOpen : EuiMessageBase
{
    public Guid OperationId;
    public Guid DocumentId;
    public int ExpectedRevision;
}

/// <summary>Explicitly create a new draft from retained effective policy, never overwrite its source.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenThemeSourceRecover : EuiMessageBase
{
    public Guid ViewId;
    public int ExpectedRevision;
    public Guid OperationId;
}
