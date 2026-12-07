using System.IO;
using System.Linq;
using System.Threading;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Content.Server._KS14.Procedural.Editor;

[AdminCommand(AdminFlags.Mapping)]
public sealed partial class KsProcgenExportGridCommand : LocalizedEntityCommands
{
    private static readonly ResPath ExportDirectory = new("/ProcgenExports");
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenHybridStageSystem _hybrids = default!;
    [Dependency] private IResourceManager _resources = default!;
    public override string Command => "ksprocgen_export_grid";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1 || !EntityUid.TryParse(args[0], out var rootUid) || !rootUid.IsValid())
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_export_grid-help"));
            return;
        }
        var stage = _ownership.Snapshot().OfType<KsProcgenHybridStage>().SingleOrDefault(candidate => candidate.MapUid == rootUid);
        if (stage == null)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_export_grid-failed", ("reason", "HybridExportOwnerMissing")));
            return;
        }
        if (!_hybrids.TryBuildDiagnosticGrid(stage, out var grid, out var issue))
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_export_grid-failed", ("reason", issue!.Code)));
            return;
        }
        var key = Guid.NewGuid().ToString("N");
        var temporary = ExportDirectory / (key + ".tmp");
        var destination = ExportDirectory / (key + ".yml");
        var created = false;
        try
        {
            _resources.UserData.CreateDir(ExportDirectory);
            if (_resources.UserData.Exists(destination)) throw new IOException("Export key collision.");
            using (var stream = _resources.UserData.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using var bounded = new KsProcgenProjectFileStream(stream, 16_777_216, CancellationToken.None);
                using var writer = new StreamWriter(bounded);
                var yaml = new YamlStream { new YamlDocument(grid!.ToYaml()) };
                yaml.Save(new YamlMappingFix(new Emitter(writer)), assignAnchors: false);
            }
            _resources.UserData.Rename(temporary, destination);
            created = false;
            shell.WriteLine(Loc.GetString("cmd-ksprocgen_export_grid-saved", ("path", destination.ToString())));
        }
        catch (Exception exception)
        {
            shell.WriteError(Loc.GetString("cmd-ksprocgen_export_grid-failed",
                ("reason", exception is KsProcgenCapturedPrototypeException limit ? limit.Code : "HybridExportWriteFailed")));
        }
        finally
        {
            if (created)
            {
                try { _resources.UserData.Delete(temporary); }
                catch (Exception) { shell.WriteError(Loc.GetString("cmd-ksprocgen_export_grid-cleanup-failed", ("path", temporary.ToString()))); }
            }
        }
    }
}
