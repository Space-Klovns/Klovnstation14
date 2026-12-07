using System.Text.Json;
using Content.Shared.Atmos.Prototypes;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural.Editor;

internal sealed record KsProcgenEditorProjectSeed(KsProcgenEditorProjectValues Values, KsProcgenUtilityDraft Utilities, string Key);

public sealed partial class KsProcgenProjectLibrarySystem
{
    internal bool TrySaveEditor(KsProcgenProject project, KsProcgenEditorProjectValues values,
        out string? key, out KsProcgenIssue? issue)
    {
        key = null;
        if (!TryMatchEditorForm(project, values, out _, out issue) ||
            !_documents.TryExportProject(project, out var source, out issue)) return false;
        return TryStore(project, source!, out key, out issue, cancellationToken: default, editorForm: values);
    }

    internal bool TryLoadEditor(string key, out KsProcgenEditorProjectSeed? seed, out KsProcgenIssue? issue)
    {
        seed = null;
        KsProcgenEditorProjectValues? form = null;
        KsProcgenUtilityDraft? utilities = null;
        if (!TryLoadStored(key, out _, out _, out _, out _, out issue, allowNativeSources: false, allowRoomMaps: false,
                cancellationToken: default, validatedEditor: (saved, capturedUtilities) => { form = saved.Copy(); utilities = capturedUtilities; })) return false;
        if (form == null) { issue = new("ProjectEditorFormRequired", "This project has no reversible editor form."); return false; }
        seed = new(form, utilities!, key); return true;
    }

    private bool TryMatchEditorForm(KsProcgenProject project, KsProcgenEditorProjectValues values,
        out KsProcgenUtilityDraft? utilities, out KsProcgenIssue? issue)
    {
        utilities = null;
        issue = new("InvalidProjectEditorForm", "A supported bounded editor form matching this complete project is required.");
        if (project == null || values == null || values.SchemaVersion != 1 || values.Theme == null || values.Theme.Utilities == null || values.Scene == null ||
            !Enum.IsDefined(values.ElectricalBaseOrigin) ||
            values.ElectricalBaseOrigin == KsProcgenElectricalBaseOrigin.RecoveredEffective && !values.Theme.Utilities.CustomElectrical ||
            !Guid.TryParseExact(project.DocumentId, "N", out var documentId) || project.Revision < 1 ||
            !values.Theme.TryBuild(documentId, project.Revision, out var content, out issue) ||
            !values.Scene.TryBuild(out var request, out issue)) return false;
        if (JsonSerializer.SerializeToUtf8Bytes(values, options: Options).Length > 262144)
        { issue = new("ProjectEditorFormBudget", "The editor form exceeds its byte allowance."); return false; }
        var original = project.CopySpec();
        if (original.Utilities == null || !KsProcgenUtilityDraft.TrySnapshot(original.Utilities,
                id => ProtoMan.HasIndex<GasPrototype>(id), id => ProtoMan.HasIndex<EntityPrototype>(id), out var retained, out issue)) return false;
        retained!.TryElectrical(KsProcgenThemeUtilityValues.ElectricalBaseId, out var baseline);
        if (values.Theme.Utilities.CustomElectrical && baseline == null)
        { issue = new("ProjectEditorElectricalBaseRequired", "Custom electrical forms require their retained original base."); return false; }
        if (!values.Theme.Utilities.TryBuild(ProtoMan, documentId, project.Revision, values.Theme.ElectricalProfile,
                out utilities, out issue, capturedBase: baseline)) return false;
        if (!KsProcgenProject.TryCapture(ProtoMan, new()
        {
            DocumentId = project.DocumentId, Revision = project.Revision, Content = content!.CopySpec(), Utilities = utilities!.CopySpec(),
            Areas = new(StringComparer.Ordinal) { ["SavedThemeRoom"] = new() { Request = request!, Theme = "Theme" } },
        }, out var rebuilt, out issue)) return false;
        if (!_documents.TryMatchProject(project, rebuilt!, out issue))
        { utilities = null; issue = new("ProjectEditorFormDrift", "The stored form and project source describe different declarations."); return false; }
        return true;
    }
}
