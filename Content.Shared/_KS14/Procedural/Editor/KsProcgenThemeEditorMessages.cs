using System.Linq;
using Content.Shared.Eui;
using Robust.Shared.Maths;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Procedural.Editor;

/// <summary>Editable room style, independent of shape and fixture coordinates.</summary>
[Serializable, NetSerializable, DataDefinition]
public sealed partial class KsProcgenThemeEditorValues
{
    [DataField] public string Name = "Room theme";
    [DataField] public string TilePack = string.Empty;
    [DataField] public string WallPack = string.Empty;
    [DataField] public string LightPack = string.Empty;
    [DataField] public string EntityPack = string.Empty;
    [DataField] public string AtmosphereProfile = string.Empty;
    [DataField] public string ElectricalProfile = string.Empty;
    [DataField] public float FurnishingDensity = 0.2f;
    [DataField] public float LightingCoverage = 0.85f;
    [DataField] public bool CoherentContents = true;
    [DataField] public bool KeepCenterOpen = true;
    [DataField] public bool AllowLooseItems = true;
    [DataField] public KsProcgenThemeUtilityValues Utilities = new();
    [DataField] public KsProcgenThemeFurnishingValues Furnishings = new();

    public KsProcgenThemeEditorValues Copy() => new()
    {
        Name = Name, TilePack = TilePack, WallPack = WallPack, LightPack = LightPack, EntityPack = EntityPack,
        AtmosphereProfile = AtmosphereProfile, ElectricalProfile = ElectricalProfile,
        FurnishingDensity = FurnishingDensity, LightingCoverage = LightingCoverage,
        CoherentContents = CoherentContents, KeepCenterOpen = KeepCenterOpen, AllowLooseItems = AllowLooseItems,
        Utilities = Utilities?.Copy()!, Furnishings = Furnishings?.Copy()!,
    };

    public bool SameValues(KsProcgenThemeEditorValues? other) => other != null &&
        Name == other.Name && TilePack == other.TilePack && WallPack == other.WallPack &&
        LightPack == other.LightPack && EntityPack == other.EntityPack &&
        AtmosphereProfile == other.AtmosphereProfile && ElectricalProfile == other.ElectricalProfile &&
        FurnishingDensity.Equals(other.FurnishingDensity) && LightingCoverage.Equals(other.LightingCoverage) &&
        CoherentContents == other.CoherentContents && KeepCenterOpen == other.KeepCenterOpen &&
        AllowLooseItems == other.AllowLooseItems && Utilities != null && Utilities.SameValues(other.Utilities) && Furnishings != null && Furnishings.SameValues(other.Furnishings);

    public bool TryBuild(Guid documentId, int revision, out KsProcgenContentDraft? draft, out KsProcgenIssue? issue)
    {
        draft = null;
        if (Furnishings == null || !Furnishings.ValidFields() || Utilities == null || !Utilities.ValidFields() || string.IsNullOrWhiteSpace(Name) || Name.Length > 128 ||
            new[] { TilePack, WallPack, LightPack, EntityPack, AtmosphereProfile, ElectricalProfile }.Any(value => value == null || value.Length > 128) ||
            !float.IsFinite(FurnishingDensity) || FurnishingDensity is < 0 or > 1 ||
            !float.IsFinite(LightingCoverage) || LightingCoverage is < 0 or > 1)
        { issue = new("InvalidThemeEditorValues", "A bounded name, pack IDs and fractions between zero and one are required."); return false; }
        List<KsProcgenWeightedPackReference> Pack(string id) => string.IsNullOrEmpty(id) ? new() : new() { new() { Pack = id } };
        var spec = new KsProcgenContentDraftSpec
        {
            DocumentId = documentId.ToString("N"), Revision = revision,
            Themes = new() { ["Theme"] = new()
            {
                AtmosphereProfile = Utilities.CustomAtmosphere ? KsProcgenThemeUtilityValues.AtmosphereId : string.IsNullOrEmpty(AtmosphereProfile) ? null : AtmosphereProfile,
                ElectricalProfile = Utilities.CustomElectrical ? KsProcgenThemeUtilityValues.ElectricalId : string.IsNullOrEmpty(ElectricalProfile) ? null : ElectricalProfile,
                TilePacks = Pack(TilePack), WallPacks = Pack(WallPack), LightingPacks = Pack(LightPack),
                EntityPacks = Pack(Furnishings.Enabled ? KsProcgenThemeFurnishingValues.PackId : EntityPack), Goals = new()
                {
                    FurnishingDensity = FurnishingDensity, LightingCoverage = LightingCoverage,
                    CoherentContents = CoherentContents, KeepCenterOpen = KeepCenterOpen, AllowLooseItems = AllowLooseItems,
                },
            } },
        };
        if (Furnishings.Enabled)
        {
            spec.Entities.Add(KsProcgenThemeFurnishingValues.PackId, Furnishings.BuildPack());
            foreach (var assembly in Furnishings.Assemblies) spec.Assemblies.Add(assembly.Id, assembly.BuildAssembly());
            foreach (var arrangement in Furnishings.Arrangements) spec.Assemblies.Add(arrangement.Id, arrangement.BuildAssembly());
        }
        return KsProcgenContentDraft.TrySnapshot(spec, out draft, out issue);
    }
}

[Serializable, NetSerializable]
public sealed class KsProcgenThemeEditorState : EuiStateBase
{
    public Guid DocumentId;
    public int Revision;
    public KsProcgenThemeEditorValues Values = new();
    public string[] TilePacks = [];
    public string[] WallPacks = [];
    public string[] LightPacks = [];
    public string[] EntityPacks = [];
    public KsProcgenThemeAssemblyChoice[] Assemblies = [];
    public string[] AtmosphereProfiles = [];
    public string[] ElectricalProfiles = [];
    public string[] Gases = [];
    public string Status = string.Empty;
    public string Detail = string.Empty;
    public bool CatalogTruncated;
    public Guid AcknowledgedOperation;
    public bool CanUndo;
    public bool CanRedo;
    public bool HasCapturedElectricalBase;
    public KsProcgenElectricalBaseOrigin ElectricalBaseOrigin;
    public string[] ElectricalRebaseChanges = [];
    public string SavedKey = string.Empty;
    public string InspectionKey = string.Empty;
    public Guid SourceOpenAcknowledged;
    public string SourceOpenIssue = string.Empty;
    public int SavedRevision = -1;
    public KsProcgenThemeSceneState Scene = new();
    public KsProcgenSceneAuthoringValues? OpeningScene;
}

[Serializable, NetSerializable]
public sealed class KsProcgenThemeEditorSave : EuiMessageBase
{
    public int ExpectedRevision;
    public KsProcgenThemeEditorValues Values = new();
}

[Serializable, NetSerializable]
public enum KsProcgenThemeEditorAction : byte { UpdateDraft, Save, Undo, Redo, RebaseElectrical }

/// <summary>Session-bound editing intention; the server validates and owns the accepted revision.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenThemeEditorEdit : EuiMessageBase
{
    public Guid DocumentId;
    public Guid OperationId;
    public int ExpectedRevision;
    public KsProcgenThemeEditorAction Action;
    public KsProcgenThemeEditorValues Values = new();
}

/// <summary>Generation intent for this editor's saved revision. No client-supplied scene handles.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenThemeSceneRequest : EuiMessageBase
{
    public Guid DocumentId;
    public Guid OperationId;
    public int ExpectedRevision;
    public KsProcgenThemeSceneAction Action;
    public int Width = 8;
    public int Height = 8;
    public int Seed = 17;
    public bool CustomShape;
    public bool EncloseShape;
    public List<Vector2i> ShapeCells = new();
    public KsProcgenThemeConnectionValues Connections = new();
}

[Serializable, NetSerializable]
public enum KsProcgenThemeSceneAction : byte { Generate, Discard, Cancel, ValidateConnections, SaveProject }

/// <summary>Display-only scene evidence; identifiers cannot authorize publication or deletion.</summary>
[Serializable, NetSerializable]
public sealed class KsProcgenThemeSceneState
{
    public Guid AcknowledgedOperation;
    public string Status = "ks-procgen-theme-scene-ready";
    public string Detail = string.Empty;
    public bool HasScene;
    public bool CanGenerate;
    public bool CanSaveProject;
    public string ProjectKey = string.Empty;
    public int Revision = -1;
    public string Map = string.Empty;
    public string Root = string.Empty;
    public string Grid = string.Empty;
    public string SearchStatus = string.Empty;
    public string CleanupIssueCode = string.Empty;
    public bool JobActive;
    public bool CancellationRequested;
    public KsProcgenThemeJobPhase JobPhase;
    public KsProcgenHostedEditorGasReport? Atmosphere;
    public KsProcgenThemeSceneAttempt[] Attempts = [];
}

/// <summary>Detached diagnostics for at most sixteen complete native attempts; no scene authority.</summary>
[Serializable, NetSerializable]
public sealed record KsProcgenThemeSceneAttempt(int Number, int CandidateOrdinal, string Phase,
    string IssueCode, bool RetirementVerified);

[Serializable, NetSerializable]
public enum KsProcgenThemeJobPhase : byte { Idle, Queued, Definitions, Searching, ObservingAtmosphere }

/// <summary>Recorded authoring provenance, never native operation or original-history certification.</summary>
[Serializable, NetSerializable]
public enum KsProcgenElectricalBaseOrigin : byte { CapturedNative, RecoveredEffective }
