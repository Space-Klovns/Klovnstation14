#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames;
using Content.Server.GameTicking;
using Content.Shared.GameTicking;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Ghost;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>Shared setup for the minigame framework tests: a real round, ghost sessions, the test minigame type.</summary>
public abstract class KsMinigameTestBase : GameTest
{
    // A real round: lobbies can only be created while one runs.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = false };

    // The pool loads every [TestPrototypes] in the assembly into each pair, so these are declared once.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsMinigameLobbyBase
  id: KsTestMinigameLobby
  components:
  - type: KsTestMinigame

- type: ksMinigame
  id: KsTestMinigame
  name: ks-minigames-random
  description: ks-minigames-random
  minPlayers: 2
  maxPlayers: 4
  endDelay: 1
  idleTimeout: 600
  lobbyEntity: KsTestMinigameLobby
  characterCopy:
    replacedSpecies:
    - Vox
    fallbackSpecies: Human

- type: ksMinigame
  id: KsTestMinigameQuickIdle
  name: ks-minigames-random
  description: ks-minigames-random
  idleTimeout: 1
  lobbyEntity: KsTestMinigameLobby

- type: ksMinigame
  id: KsTestMinigameUnlimited
  name: ks-minigames-random
  description: ks-minigames-random
  minPlayers: 2
  idleTimeout: 600
  lobbyEntity: KsTestMinigameLobby

- type: ksMinigame
  id: KsTestMinigameCooldown
  name: ks-minigames-random
  description: ks-minigames-random
  minPlayers: 2
  idleTimeout: 600
  createCooldown: 30
  lobbyEntity: KsTestMinigameLobby

- type: ksMinigame
  id: KsTestMinigameCapped
  name: ks-minigames-random
  description: ks-minigames-random
  minPlayers: 2
  idleTimeout: 600
  maxLobbies: 3
  lobbyEntity: KsTestMinigameLobby

- type: entity
  id: KsTestMinigameKitItemA
  components:
  - type: Item

- type: entity
  id: KsTestMinigameKitItemB
  components:
  - type: Item

- type: startingGear
  id: KsTestMinigameKitGearA
  equipment:
    pocket1: KsTestMinigameKitItemA

- type: startingGear
  id: KsTestMinigameKitGearB
  equipment:
    pocket1: KsTestMinigameKitItemB
";

    protected readonly ProtoId<KsMinigamePrototype> TestMinigame = "KsTestMinigame";
    protected readonly ProtoId<KsMinigamePrototype> QuickIdleMinigame = "KsTestMinigameQuickIdle";
    protected readonly ProtoId<KsMinigamePrototype> UnlimitedMinigame = "KsTestMinigameUnlimited";
    protected readonly ProtoId<KsMinigamePrototype> CooldownMinigame = "KsTestMinigameCooldown";
    protected readonly ProtoId<KsMinigamePrototype> CappedMinigame = "KsTestMinigameCapped";

    protected KsMinigameLobbySystem Lobbies => Server.EntMan.System<KsMinigameLobbySystem>();
    protected KsMinigameOptionsSystem Options => Server.EntMan.System<KsMinigameOptionsSystem>();
    protected KsTestMinigameSystem TestSystem => Server.EntMan.System<KsTestMinigameSystem>();

    [SetUp]
    public async Task ResetLog()
    {
        await Server.WaitPost(() => TestSystem.Reset());
    }

    /// <summary>Real session first, then dummies: each attached to a fresh ghost.</summary>
    protected async Task<List<ICommonSession>> GhostSessions(int count)
    {
        var sessions = new List<ICommonSession> { Pair.Player! };
        sessions.AddRange(await Server.AddDummySessions(count - 1));
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);
        });
        return sessions;
    }

    protected void Attach(ICommonSession session, bool ghost)
    {
        var uid = Server.EntMan.SpawnEntity(null, MapCoordinates.Nullspace);
        if (ghost)
            Server.EntMan.AddComponent<GhostComponent>(uid);
        Server.PlayerMan.SetAttachedEntity(session, uid);
    }

    /// <summary>Runs an action on the server thread and returns its result.</summary>
    protected async Task<T> OnServer<T>(System.Func<T> action)
    {
        T result = default!;
        await Server.WaitPost(() => result = action());
        return result;
    }

    protected Entity<KsMinigameLobbyComponent> CreateLobby(ICommonSession host)
    {
        Assert.That(Lobbies.Create(host, TestMinigame, out var lobby), Is.Null);
        return lobby;
    }

    protected static void AssertRefused(KsPopupMessage? refusal, KsPopupMessage expected)
    {
        Assert.That(refusal, Is.Not.Null, $"expected a refusal: {expected.Id}");
        Assert.That(refusal!.Value.Id, Is.EqualTo(expected.Id));
    }

    protected async Task RunSeconds(double seconds)
    {
        var ticks = (int) (seconds * (float) Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().TickRate);
        await Pair.RunTicksSync(ticks);
    }

    protected bool IsInRound() => Server.EntMan.System<GameTicker>().RunLevel == GameRunLevel.InRound;

    protected async Task AssertCursorPopup(Content.Shared._KS14.PopupLocalization.KsPopupMessage message)
    {
        var expected = "";
        await Client.WaitPost(() => expected = Client.ResolveDependency<Robust.Shared.Localization.ILocalizationManager>().GetString(message.Id));
        await Client.WaitAssertion(() =>
        {
            var labels = CEntMan.System<Content.Client.Popups.PopupSystem>().CursorLabels.Select(label => label.Text).ToList();
            Assert.That(labels, Does.Contain(expected), $"the member saw {message.Id}");
        });
    }
}
