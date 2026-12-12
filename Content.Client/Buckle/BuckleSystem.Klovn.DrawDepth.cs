using Content.Client._KS14.SpriteDepth;
using Content.Shared.Buckle.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client.Buckle;

/// <summary>
///     Draws an entity buckled to a strap that faces away from the screen under the strap, as a contributor to
///         <see cref="KsDrawDepthSystem"/>: the base depth it keeps is also what death, lying down and climbing change,
///         which saving and restoring the depth here did not follow.
/// </summary>
internal sealed partial class BuckleSystem
{
    [Dependency] private KsDrawDepthSystem _ksDrawDepthSystem = default!;

    [Dependency] private EntityQuery<StrapComponent> _ksStrapQuery = default!;

    [SubscribeLocalEvent]
    private void OnKsGetDrawDepth(Entity<BuckleComponent> ent, ref KsGetDrawDepthEvent args)
    {
        if (ent.Comp.BuckledTo is not { } strapUid ||
            !_ksStrapQuery.TryComp(strapUid, out var strapComponent) ||
            !strapComponent.ModifyBuckleDrawDepth ||
            !_spriteQuery.TryComp(strapUid, out var strapSprite))
        {
            return;
        }

        // Refreshed from now on whenever the strap turns on the screen, whoever turns it: the eye, its grid, itself.
        _ksDrawDepthSystem.EnsureScreenFacing(strapUid);
        if (_ksDrawDepthSystem.GetScreenDirection(strapUid) == Direction.North)
            args.LimitBelow(strapSprite.DrawDepth - 1);
    }

    [SubscribeLocalEvent]
    private void OnStrapKsScreenFacingChanged(Entity<StrapComponent> ent, ref KsScreenFacingChangedEvent args)
    {
        KsRefreshBuckledDrawDepths(ent);
    }

    /// <summary>
    ///     What is drawn relative to a strap follows it: a strap that was raised, over a table, takes who is buckled to it
    ///         along.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnStrapKsDrawDepthChanged(Entity<StrapComponent> ent, ref KsDrawDepthChangedEvent args)
    {
        KsRefreshBuckledDrawDepths(ent);
    }

    private void KsRefreshBuckledDrawDepths(Entity<StrapComponent> strap)
    {
        foreach (var buckledUid in strap.Comp.BuckledEntities)
            _ksDrawDepthSystem.Refresh(buckledUid);
    }

    /// <summary>
    ///     Refreshes the depth of whoever is buckled, or was drawn differently for it, after the appearance handlers that
    ///         change the base depth have run.
    /// </summary>
    private void KsRefreshDrawDepthOnAppearance(Entity<BuckleComponent> ent)
    {
        if (ent.Comp.Buckled || HasComp<KsDrawDepthComponent>(ent))
            _ksDrawDepthSystem.Refresh(ent.Owner);
    }
}
