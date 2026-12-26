using Content.Shared.CCVar;
using Content.Shared.Ghost;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Content.Shared.Stealth.Components;
using Content.Shared.Whitelist;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;

namespace Content.Client.StatusIcon;

/// <summary>
/// This handles rendering gathering and rendering icons on entities.
/// </summary>
public sealed partial class StatusIconSystem : SharedStatusIconSystem
{
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IPlayerManager _playerManager = default!;
    [Dependency] private EntityWhitelistSystem _entityWhitelist = default!;

    private bool _globalEnabled;
    private bool _localEnabled;

    /// <inheritdoc/>
    public override void Initialize()
    {
        Subs.CVar(_configuration, CCVars.LocalStatusIconsEnabled, OnLocalStatusIconChanged, true);
        Subs.CVar(_configuration, CCVars.GlobalStatusIconsEnabled, OnGlobalStatusIconChanged, true);
    }

    // KS14 start: the overlay manager outlives this system, and the overlay holds its systems
    public override void Shutdown()
    {
        base.Shutdown();

        _overlay.RemoveOverlay<StatusIconOverlay>();
    }
    // KS14 end

    private void OnLocalStatusIconChanged(bool obj)
    {
        _localEnabled = obj;
        UpdateOverlayVisible();
    }

    private void OnGlobalStatusIconChanged(bool obj)
    {
        _globalEnabled = obj;
        UpdateOverlayVisible();
    }

    private void UpdateOverlayVisible()
    {
        if (_overlay.RemoveOverlay<StatusIconOverlay>())
            return;

        if (_globalEnabled && _localEnabled)
            _overlay.AddOverlay(new StatusIconOverlay());
    }

    public List<StatusIconData> GetStatusIcons(EntityUid uid, MetaDataComponent? meta = null)
    {
        var list = new List<StatusIconData>();
        KsGetStatusIcons(uid, list, meta); // KS14: split off, to fill a reused list
        return list;
    }

    // KS14 start
    /// <summary>
    ///     <see cref="GetStatusIcons"/> into a list of the caller's, which is cleared first.
    /// </summary>
    public void KsGetStatusIcons(EntityUid uid, List<StatusIconData> list, MetaDataComponent? meta = null)
    {
        list.Clear();
        // KS14 end
        if (!Resolve(uid, ref meta))
            return; // KS14: list -> nothing

        if (meta.EntityLifeStage >= EntityLifeStage.Terminating)
            return; // KS14: list -> nothing

        var ev = new GetStatusIconsEvent(list);
        RaiseLocalEvent(uid, ref ev);
        /* return ev.StatusIcons; */ // KS14: removed, handlers only ever add to the list
    }

    /// <summary>
    /// For overlay to check if an entity can be seen.
    /// </summary>
    public bool IsVisible(Entity<MetaDataComponent> ent, StatusIconData data)
    {
        var viewer = _playerManager.LocalSession?.AttachedEntity;

        // Always show our icons to our entity
        if (viewer == ent.Owner)
            return true;

        if (data.VisibleToGhosts && HasComp<GhostComponent>(viewer))
            return true;

        if (data.HideInContainer && (ent.Comp.Flags & MetaDataFlags.InContainer) != 0)
            return false;

        if (data.HideOnStealth && TryComp<StealthComponent>(ent, out var stealth) && stealth.Enabled)
            return false;

        if (TryComp<SpriteComponent>(ent, out var sprite) && !sprite.Visible)
            return false;

        if (data.ShowTo != null && !_entityWhitelist.IsValid(data.ShowTo, viewer))
            return false;

        return true;
    }
}
