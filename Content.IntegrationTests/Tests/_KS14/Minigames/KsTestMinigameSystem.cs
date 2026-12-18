#nullable enable
using System.Collections.Generic;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>Marks a lobby entity as the test minigame type.</summary>
[RegisterComponent]
public sealed partial class KsTestMinigameComponent : Component;

/// <summary>
///     A minigame type for the framework tests: one host option, one host option that narrows the player limit, one
///         player option whose choices depend on the host option (k1 and k2 with preview gear, k3 without), and a log
///         of the hooks the framework raised. The test
///         assembly's systems are registered on both sides; only the server half is used.
/// </summary>
public sealed partial class KsTestMinigameSystem : EntitySystem
{
    public const string ModeOption = "mode";
    public const string SizeOption = "size";
    public const string KitOption = "kit";
    public const string SmallSize = "small";

    public readonly ProtoId<StartingGearPrototype> KitGearA = "KsTestMinigameKitGearA";
    public readonly ProtoId<StartingGearPrototype> KitGearB = "KsTestMinigameKitGearB";

    public int StartedCount;
    public readonly List<(NetUserId User, KsMinigameLeaveReason Reason, KsMinigamePhase Phase)> Left = new();
    public readonly List<KsMinigameCloseReason> Closed = new();
    public bool CancelStart;
    public bool FailStart;

    public void Reset()
    {
        StartedCount = 0;
        Left.Clear();
        Closed.Clear();
        CancelStart = false;
        FailStart = false;
    }

    [SubscribeLocalEvent]
    private void OnGetOptions(Entity<KsTestMinigameComponent> entity, ref KsGetMinigameOptionsEvent args)
    {
        args.Options.Add(new KsMinigameOption(ModeOption, "ks-minigames-random", KsMinigameOptionScope.Host,
            Choices("a", "b"), AllowRandom: true, ShowInBrowser: true));
        args.Options.Add(new KsMinigameOption(SizeOption, "ks-minigames-random", KsMinigameOptionScope.Host,
            Choices(SmallSize, "big"), AllowRandom: false));

        var kits = args.Settings.GetValueOrDefault(ModeOption) == "b"
            ? Choices("k3")
            : new List<KsMinigameChoice>
            {
                new("k1", "ks-minigames-random", PreviewGear: KitGearA),
                new("k2", "ks-minigames-random", PreviewGear: KitGearB),
            };
        args.Options.Add(new KsMinigameOption(KitOption, "ks-minigames-random", KsMinigameOptionScope.Player, kits));
    }

    [SubscribeLocalEvent]
    private void OnGetLimits(Entity<KsTestMinigameComponent> entity, ref KsGetMinigamePlayerLimitsEvent args)
    {
        if (args.Settings.GetValueOrDefault(SizeOption) == SmallSize)
            args.Max = System.Math.Min(args.Max, 2);
    }

    [SubscribeLocalEvent]
    private void OnCanStart(Entity<KsTestMinigameComponent> entity, ref KsMinigameCanStartEvent args)
    {
        if (!CancelStart)
            return;
        args.Cancelled = true;
        args.Reason = KsPopupMessage.Create("ks-minigames-refused-locked");
    }

    [SubscribeLocalEvent]
    private void OnStarted(Entity<KsTestMinigameComponent> entity, ref KsMinigameStartedEvent args)
    {
        StartedCount++;
        // The lobby system exists on the server only.
        if (FailStart)
            EntityManager.System<KsMinigameLobbySystem>().Close((entity, Comp<KsMinigameLobbyComponent>(entity)), KsMinigameCloseReason.StartFailed);
    }

    [SubscribeLocalEvent]
    private void OnMemberLeft(Entity<KsTestMinigameComponent> entity, ref KsMinigameMemberLeftEvent args)
    {
        Left.Add((args.User, args.Reason, args.Phase));
    }

    [SubscribeLocalEvent]
    private void OnClosing(Entity<KsTestMinigameComponent> entity, ref KsMinigameClosingEvent args)
    {
        Closed.Add(args.Reason);
    }

    private static List<KsMinigameChoice> Choices(params string[] values)
    {
        var choices = new List<KsMinigameChoice>();
        foreach (var value in values)
            choices.Add(new KsMinigameChoice(value, "ks-minigames-random"));
        return choices;
    }
}
