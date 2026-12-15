using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server._KS14.SupplyPod;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.SalvageTablet;

public sealed partial class KsSalvageTabletSystem
{
    /// <summary>
    ///     Scanning a body for a task.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAfterInteract(Entity<KsSalvageTabletComponent> entity, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } targetUid || !_mobStateSystem.IsDead(targetUid))
            return;

        args.Handled = true;

        if (!TryGetAccount(entity, out _))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-scan-logged-out"), entity.Owner, args.User);
            return;
        }

        _doAfterSystem.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, entity.Comp.ScanDelay, new KsSalvageTabletScanDoAfterEvent(), entity.Owner, target: targetUid, used: entity.Owner)
        {
            NeedHand = true,
            BreakOnMove = true,
        });
    }

    [SubscribeLocalEvent]
    private void OnScanDoAfter(Entity<KsSalvageTabletComponent> entity, ref KsSalvageTabletScanDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } targetUid || !_mobStateSystem.IsDead(targetUid))
            return;

        args.Handled = true;

        if (_scannedQuery.HasComp(targetUid))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-scan-already"), targetUid, args.User);
            return;
        }

        if (!TryGetAccount(entity, out var accountEntity))
            return;

        var targetPrototype = Prototype(targetUid)?.ID;
        if (targetPrototype == null ||
            !Advance<KsSalvageCorpseObjective>(accountEntity.AsNullable(), objective => objective.Prototypes.Contains(targetPrototype)))
        {
            _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-scan-unwanted"), targetUid, args.User);
            return;
        }

        EnsureComp<KsSalvageTabletScannedComponent>(targetUid);
        _popupSystem.PopupEntity(KsPopupMessage.Create("ks-salvage-tablet-scan-counted"), targetUid, args.User);
    }
}
