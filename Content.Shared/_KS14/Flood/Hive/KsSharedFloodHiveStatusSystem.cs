using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.ActionBlocker;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Hive;

/// <summary>
/// Takes the overseer's directive from the hive window. The overseer's client predicts it.
/// </summary>
public abstract partial class KsSharedFloodHiveStatusSystem : EntitySystem
{
    [Dependency] protected IGameTiming GameTiming = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [SubscribeLocalEvent]
    private void OnDirective(Entity<KsFloodFormComponent> entity, ref KsFloodDirectiveMessage args)
    {
        if (args.Actor != entity.Owner || !HasComp<KsFloodOverseerComponent>(entity) ||
            !TryComp<KsFloodHiveStatusComponent>(entity, out var statusComponent) ||
            EntityManager.IsQueuedForDeletion(entity.Owner) ||
            !_userInterfaceSystem.IsUiOpen(entity.Owner, KsFloodUiKey.Hive, entity.Owner) ||
            !IsValidDirective(args.Text))
            return;

        // The window skips input validation, so that dead members can use it.
        if (!_actionBlockerSystem.CanInteract(entity.Owner, entity.Owner))
        {
            _formSystem.Refuse(entity, KsPopupMessage.Create("ks-flood-directive-unable"));
            return;
        }

        if (GameTiming.CurTime < GetNextDirective((entity.Owner, statusComponent)))
        {
            _formSystem.Refuse(entity, KsPopupMessage.Create("ks-flood-directive-cooldown"));
            return;
        }

        SetDirective((entity.Owner, statusComponent), args.Text.Trim());
    }

    /// <summary>
    /// When the directive may next be changed. A client only knows what it was last told.
    /// </summary>
    protected virtual TimeSpan GetNextDirective(Entity<KsFloodHiveStatusComponent> entity)
        => entity.Comp.NextDirective;

    /// <summary>
    /// Replaces the directive on the overseer's own body. The server also gives it to the hive.
    /// </summary>
    protected virtual void SetDirective(Entity<KsFloodHiveStatusComponent> entity, string directive)
    {
        if (entity.Comp.Report is not { } report)
            return;

        report.Directive = directive;
        SetStatus(entity, report, GameTiming.CurTime + report.DirectiveCooldown);
    }

    /// <summary>
    /// Changes what a member knows, if it differs.
    /// </summary>
    protected void SetStatus(Entity<KsFloodHiveStatusComponent> entity, KsFloodHiveReport report, TimeSpan nextDirective)
    {
        if (entity.Comp.Report == report && entity.Comp.NextDirective == nextDirective)
            return;

        entity.Comp.Report = report;
        entity.Comp.NextDirective = nextDirective;
        Dirty(entity);
        OnStatusChanged(entity);
    }

    /// <summary>
    /// Called when this side changes what a member knows.
    /// </summary>
    protected virtual void OnStatusChanged(Entity<KsFloodHiveStatusComponent> entity)
    {
    }

    // The text comes from a client, which can send null whatever the field's type says.
    private static bool IsValidDirective(string? text)
    {
        if (text is not { Length: <= KsFloodDirectiveMessage.MaxLength })
            return false;

        foreach (var character in text)
        {
            if (char.IsControl(character))
                return false;
        }

        return true;
    }
}
