using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared.Administration;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Player;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>At most one inspector per player and eight source snapshots globally.</summary>
public sealed partial class KsProcgenThemeSourceWorkspaceSystem : EntitySystem
{
    [Dependency] private EuiManager _euis = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private KsProcgenThemeLibrarySystem _library = default!;
    private readonly Dictionary<ICommonSession, KsProcgenThemeSourceEui> _views = new();
    private const int MaximumViews = 8;

    internal bool Open(ICommonSession player, string key, out KsProcgenIssue? issue)
    {
        issue = null;
        if (!_admins.HasAdminFlag(player, AdminFlags.Mapping))
        { issue = new("SourceInspectorPermissionRequired", "Mapping permission is required."); return false; }
        if (string.IsNullOrWhiteSpace(key) || key.Length > 64)
        { issue = new("InvalidThemeEditorKey", "A saved theme key is required."); return false; }
        if (!_views.ContainsKey(player) && _views.Count >= MaximumViews)
        { issue = new("SourceInspectorViewBudget", "Close a source inspector before opening another."); return false; }
        if (!_library.TryInspectSources(key, out var inspection, out issue)) return false;
        if (!_admins.HasAdminFlag(player, AdminFlags.Mapping))
        { issue = new("SourceInspectorPermissionRequired", "Mapping permission was lost during capture."); return false; }
        if (_views.TryGetValue(player, out var previous)) previous.Close();
        var next = new KsProcgenThemeSourceEui(key, inspection!, closed =>
        {
            if (_views.TryGetValue(player, out var current) && ReferenceEquals(closed, current)) _views.Remove(player);
        }, recovery => OpenRecovery(player, recovery));
        _views[player] = next;
        try { _euis.OpenEui(next, player); return true; }
        catch (Exception exception)
        {
            _views.Remove(player); next.Closed();
            Log.Debug($"Source inspector opening failed: {exception}");
            issue = new("SourceInspectorOpenFailed", "The captured inspector could not be opened.");
            return false;
        }
    }

    private string? OpenRecovery(ICommonSession player, KsProcgenThemeRecoverySeed recovery)
    {
        if (!_admins.HasAdminFlag(player, AdminFlags.Mapping)) return "SourceInspectorPermissionRequired";
        try { _euis.OpenEui(new KsProcgenThemeEditorEui(recovery), player); return null; }
        catch (Exception exception)
        {
            Log.Debug($"Recovered theme editor opening failed: {exception}");
            return "ThemeRecoveryEditorOpenFailed";
        }
    }

    public override void Shutdown()
    {
        foreach (var view in _views.Values.ToArray())
        {
            try { view.Close(); }
            catch (Exception exception) { Log.Debug($"Source inspector close failed: {exception}"); view.Closed(); }
        }
        _views.Clear();
        base.Shutdown();
    }
}
