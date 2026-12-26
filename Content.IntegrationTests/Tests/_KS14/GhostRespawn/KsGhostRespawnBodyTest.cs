#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.GameTicking;
using Content.Server.KillTracking;
using Content.Server.Polymorph.Systems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.GhostRespawn;
using Content.Shared.Actions.Components;
using Content.Shared.CCVar;
using Content.Shared.Ghost;
using Content.Shared.Magic.Events;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Polymorph;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using ServerGhostRespawnSystem = Content.Server._KS14.GhostRespawn.GhostRespawnSystem;

namespace Content.IntegrationTests.Tests._KS14.GhostRespawn;

/// <summary>
///     Which body's loss starts a player's respawn timer, and which body's return stops it, with the timer set to start on
///         any ghosting and not, and the player there and not.
/// </summary>
[TestFixture]
[TestOf(typeof(ServerGhostRespawnSystem))]
public sealed class KsGhostRespawnBodyTest : KsGhostRespawnTestBase
{
    public enum NextLife
    {
        Mob,
        Form,
        ObjectForm,
    }

    public enum OtherBody
    {
        None,
        Alive,
        Dead,
        Gone,
    }

    private static readonly EntProtoId Deathmatch = "DeathMatch31";

    private ICommonSession? _absentSession;

    private bool IsPending(ICommonSession session) => ServerRespawn.GetRespawnTime(session) != null;

    private async Task<(EntityUid BodyUid, ICommonSession Session)> SetUpBodyAsync(bool alwaysStart, bool connected = true)
    {
        await OverrideCVar(Side.Server, KsCCVars.GhostRespawnEnabled, true);
        await OverrideCVar(Side.Server, KsCCVars.GhostRespawnAlwaysStartTimer, false);
        await OverrideCVar(Side.Server, KsCCVars.GhostRespawnCooldownSeconds, CooldownSeconds);

        var testMap = await Pair.CreateTestMap();
        var bodyUid = await SpawnPlayerBodyAsync();
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(bodyUid, testMap.GridCoords));

        // Only now, so that leaving whatever body the round gave them starts nothing.
        await OverrideCVar(Side.Server, KsCCVars.GhostRespawnAlwaysStartTimer, alwaysStart);

        _absentSession = connected ? null : await DisconnectAsync();
        var session = _absentSession ?? ServerSession!;
        await Server.WaitAssertion(() => Assert.That(IsPending(session), Is.False, "precondition: no timer yet"));
        return (bodyUid, session);
    }

    // Whatever they were left with, the player can come back to it.
    [TearDown]
    public async Task KsReconnect()
    {
        if (_absentSession is not { } session)
            return;

        _absentSession = null;
        await ConnectAsync(session);
    }

    private EntityUid SpawnLivingMob()
    {
        var uid = SEntMan.SpawnEntity(Mob, MapCoordinates.Nullspace);
        SetMobState(uid, MobState.Alive);
        return uid;
    }

    private void SetMobState(EntityUid uid, MobState state) => SEntMan.System<MobStateSystem>().ChangeMobState(uid, state);

    private void GhostForGood(NetUserId userId)
        => MoveMindTo(SEntMan.SpawnEntity(GameTicker.ObserverPrototypeName, MapCoordinates.Nullspace), userId);

    private EntityUid PolymorphPlayer(EntityUid bodyUid, ProtoId<PolymorphPrototype> polymorph)
    {
        var formUid = SEntMan.System<PolymorphSystem>().PolymorphEntity(bodyUid, polymorph);
        Assert.That(formUid, Is.Not.Null, "precondition: polymorphed");
        return formUid!.Value;
    }

    private void AssertIsIn(EntityUid uid, ICommonSession session, bool connected)
    {
        Assert.That(SEntMan.System<SharedMindSystem>().TryGetMind(session.UserId, out _, out var mindComponent), "precondition: has a mind");
        Assert.That(mindComponent!.OwnedEntity, Is.EqualTo(uid), "the player isn't in the body they should be in");
        if (connected)
            Assert.That(session.AttachedEntity, Is.EqualTo(uid), "the player isn't in the body their mind is in");
    }

    [Test]
    public async Task LosingTheBodyStartsTheTimer([Values] Loss loss, [Values] bool alwaysStart)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart);

        await Server.WaitAssertion(() =>
        {
            LoseBody(bodyUid, session.UserId, loss);
            Assert.That(IsPending(session), "losing the body didn't start the timer");
        });
    }

    [Test]
    public async Task GhostingOutOfALivingBodyStartsTheTimerIfSetTo([Values] bool alwaysStart, [Values] bool connected)
    {
        var (_, session) = await SetUpBodyAsync(alwaysStart, connected);

        await Server.WaitAssertion(() =>
        {
            GhostForGood(session.UserId);
            Assert.That(IsPending(session), Is.EqualTo(alwaysStart));
        });
    }

    /// <summary>
    ///     Else the timer would run on through that life, and be up when it ends.
    /// </summary>
    [Test]
    public async Task GoingStraightIntoAnotherLifeStartsNoTimer([Values] NextLife nextLife, [Values] bool alwaysStart, [Values] bool connected)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart, connected);

        await Server.WaitAssertion(() =>
        {
            EntityUid nextUid;
            if (nextLife == NextLife.Mob)
                MoveMindTo(nextUid = SpawnLivingMob(), session.UserId);
            else
                nextUid = PolymorphPlayer(bodyUid, nextLife == NextLife.Form ? Polymorph : ObjectPolymorph);

            AssertIsIn(nextUid, session, connected);
            Assert.That(IsPending(session), Is.False, "moving on to another life started the timer");

            // Control: that life is theirs now.
            SEntMan.DeleteEntity(nextUid);
            Assert.That(IsPending(session), Is.EqualTo(nextLife != NextLife.Form), "only losing a life that gives none back starts the timer");
        });
    }

    /// <summary>
    ///     A lost form that gives its player their own body back is no loss, unless that body is dead.
    /// </summary>
    [Test]
    public async Task ARevertedFormsLossIsOnlyTheirsIfTheirBodyIsDead(
        [Values(Loss.Death, Loss.Deletion)] Loss loss,
        [Values] bool alwaysStart,
        [Values] bool connected,
        [Values] bool originalAlive)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart, connected);

        await Server.WaitAssertion(() =>
        {
            var formUid = PolymorphPlayer(bodyUid, Polymorph);
            if (!originalAlive)
                SetMobState(bodyUid, MobState.Dead);

            Assert.That(IsPending(session), Is.False, "precondition: no timer yet");
            LoseBody(formUid, session.UserId, loss);
        });
        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() =>
        {
            AssertIsIn(bodyUid, session, connected);
            Assert.That(IsPending(session), Is.EqualTo(!originalAlive), "after the revert");

            // The body they are back in is what counts now.
            SetMobState(bodyUid, originalAlive ? MobState.Dead : MobState.Alive);
            Assert.That(IsPending(session), Is.EqualTo(originalAlive), "their own body's state doesn't count");
        });
    }

    [Test]
    public async Task ADeadBodyMadeALivingFormStopsTheTimer([Values] bool alwaysStart, [Values] bool connected)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart, connected);

        await Server.WaitAssertion(() =>
        {
            SetMobState(bodyUid, MobState.Dead);
            Assert.That(IsPending(session), "precondition: dying started the timer");

            PolymorphPlayer(bodyUid, Polymorph);
            Assert.That(IsPending(session), Is.False, "the timer ran on in the living form");
        });
    }

    /// <summary>
    ///     A body the player can't return to doesn't stop their timer: they would be left a ghost with none. Nor does a
    ///         second life's end make it theirs again.
    /// </summary>
    [Test]
    public async Task ABodyLeftForGoodKeepsTheTimerWhenRevived([Values] OtherBody otherBody, [Values] bool alwaysStart, [Values] bool connected)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart, connected);

        await Server.WaitAssertion(() =>
        {
            SetMobState(bodyUid, MobState.Dead);
            var respawnTime = ServerRespawn.GetRespawnTime(session);
            Assert.That(respawnTime, Is.Not.Null, "precondition: dying started the timer");

            GhostForGood(session.UserId);
            if (otherBody != OtherBody.None)
            {
                // As ghost roles do it, with a mind of its own.
                var otherUid = SpawnLivingMob();
                var mindSystem = SEntMan.System<SharedMindSystem>();
                mindSystem.TransferTo(mindSystem.CreateMind(session.UserId), otherUid);

                if (otherBody == OtherBody.Dead)
                    SetMobState(otherUid, MobState.Dead);
                else if (otherBody == OtherBody.Gone)
                    SEntMan.DeleteEntity(otherUid);
            }

            SetMobState(bodyUid, MobState.Critical);
            SetMobState(bodyUid, MobState.Alive);
            Assert.That(ServerRespawn.GetRespawnTime(session), Is.EqualTo(respawnTime), "a body no longer theirs stopped or moved their timer");
        });
    }

    [Test]
    public async Task GivingTheBodyBackStopsTheTimerIfItIsAlive([Values] bool alwaysStart, [Values] bool connected)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart, connected);

        await Server.WaitAssertion(() =>
        {
            SetMobState(bodyUid, MobState.Dead);
            GhostForGood(session.UserId);

            MoveMindTo(bodyUid, session.UserId);
            Assert.That(IsPending(session), "being put back in the corpse stopped the timer");

            GhostForGood(session.UserId);
            SetMobState(bodyUid, MobState.Alive);
            Assert.That(IsPending(session), "precondition: the timer runs");

            MoveMindTo(bodyUid, session.UserId);
            Assert.That(IsPending(session), Is.False, "the timer ran on after the body was given back alive");
        });
    }

    /// <summary>
    ///     Out of the body as a ghost that may return, it is still theirs.
    /// </summary>
    [Test]
    public async Task AVisitingGhostsBodyIsStillTheirs([Values] bool alwaysStart)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart);

        await Server.WaitAssertion(() =>
        {
            var mindSystem = SEntMan.System<SharedMindSystem>();
            var mindUid = mindSystem.GetMind(session.UserId)!.Value;

            mindSystem.Visit(mindUid, SEntMan.SpawnEntity(GameTicker.ObserverPrototypeName, MapCoordinates.Nullspace));
            Assert.That(IsPending(session), Is.EqualTo(alwaysStart), "after leaving it alive");

            mindSystem.UnVisit(mindUid);
            Assert.That(session.AttachedEntity, Is.EqualTo(bodyUid), "precondition: returned");
            Assert.That(IsPending(session), Is.False, "the timer ran on after they returned to the living body");

            mindSystem.Visit(mindUid, SEntMan.SpawnEntity(GameTicker.ObserverPrototypeName, MapCoordinates.Nullspace));
            SetMobState(bodyUid, MobState.Dead);
            Assert.That(IsPending(session), "their body died and no timer runs");

            SetMobState(bodyUid, MobState.Alive);
            Assert.That(IsPending(session), Is.False, "their body was revived and the timer runs on");
        });
    }

    /// <summary>
    ///     Respawned out of a corpse, by an admin too: neither that death's timer nor one from leaving the corpse runs on.
    /// </summary>
    [Test]
    public async Task ANewCharacterStartsWithoutATimer([Values] bool alwaysStart)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart);

        await Server.WaitPost(() =>
        {
            SetMobState(bodyUid, MobState.Dead);
            Assert.That(IsPending(session), "precondition: dying started the timer");
            SEntMan.System<GameTicker>().Respawn(session);
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(session.AttachedEntity, Is.Not.Null.And.Not.EqualTo(bodyUid), "precondition: respawned");
            Assert.That(SEntMan.System<MobStateSystem>().IsAlive(session.AttachedEntity!.Value), "precondition: as a living character");
            Assert.That(IsPending(session), Is.False, "the new character has a respawn timer running");
        });
    }

    /// <summary>
    ///     Without a timer they could never respawn again.
    /// </summary>
    [Test]
    public async Task WhoeverRespawnsToTheLobbyAndOnlyObservesHasATimer([Values] bool alwaysStart)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart);
        await OverrideCVar(Side.Server, CCVars.GameLobbyEnabled, true);

        await Server.WaitPost(() =>
        {
            SetMobState(bodyUid, MobState.Dead);
            var ticker = SEntMan.System<GameTicker>();
            ticker.Respawn(session);
            Assert.That(session.AttachedEntity, Is.Null, "precondition: in the lobby");
            ticker.JoinAsObserver(session);
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<GhostComponent>(session.AttachedEntity), "precondition: observes");
            Assert.That(IsPending(session), "they can never respawn");
        });
    }

    /// <summary>
    ///     As above, but asked for by the player, whose body may be long gone.
    /// </summary>
    [Test]
    public async Task ARespawnToTheLobbyAlwaysLeavesATimer([Values] bool alwaysStart, [Values] bool isBodyGone)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart);
        await OverrideCVar(Side.Server, CCVars.GameLobbyEnabled, true);
        await OverrideCVar(Side.Server, KsCCVars.GhostRespawnCooldownSeconds, 0f);

        await Server.WaitPost(() =>
        {
            SetMobState(bodyUid, MobState.Dead);
            if (isBodyGone)
                GhostForGood(session.UserId);

            Assert.That(IsPending(session), "precondition: dying started the timer");
        });
        await Pair.RunTicksSync(3);

        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new GhostRespawnActMessage()));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(session.AttachedEntity, Is.Null, "precondition: in the lobby");
            SEntMan.System<GameTicker>().JoinAsObserver(session);
            Assert.That(IsPending(session), "they can never respawn");
        });
    }

    /// <summary>
    ///     Deathmatch makes the character itself, so the spawn isn't completed as others are.
    /// </summary>
    [Test]
    public async Task ADeathmatchCharacterStartsWithoutATimer([Values] bool alwaysStart)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart);

        await Server.WaitPost(() =>
        {
            var ticker = SEntMan.System<GameTicker>();
            ticker.StartGameRule(Deathmatch);

            SetMobState(bodyUid, MobState.Dead);
            Assert.That(IsPending(session), "precondition: dying started the timer");
            ticker.Respawn(session);
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KillTrackerComponent>(session.AttachedEntity), "precondition: respawned by the rule");
            Assert.That(IsPending(session), Is.False, "the new character has a respawn timer running");
        });
    }

    /// <summary>
    ///     The spell pushes the target out as a ghost before it puts them in the caster's body.
    /// </summary>
    [Test]
    public async Task AMindSwapStartsNoTimer([Values] bool alwaysStart, [Values] bool isCaster)
    {
        var (bodyUid, session) = await SetUpBodyAsync(alwaysStart);

        await Server.WaitAssertion(() =>
        {
            var otherUid = SpawnLivingMob();
            var mindSystem = SEntMan.System<SharedMindSystem>();
            mindSystem.TransferTo(mindSystem.CreateMind(null), otherUid);

            var actionUid = SEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new MindSwapSpellEvent
            {
                Performer = isCaster ? bodyUid : otherUid,
                Target = isCaster ? otherUid : bodyUid,
                Action = (actionUid, SEntMan.EnsureComponent<ActionComponent>(actionUid)),
            });

            AssertIsIn(otherUid, session, connected: true);
            Assert.That(IsPending(session), Is.False, "a living player has a respawn timer running");
        });
    }

    /// <summary>
    ///     A wall conjured into a door goes with the door; only an original that gets its player back stays.
    /// </summary>
    [Test]
    public async Task ADeletedFormsOriginalGoesWithItIfNobodyIsBackInIt()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid originalUid = default;

        await Server.WaitPost(() =>
        {
            originalUid = SEntMan.SpawnEntity(Mob, testMap.GridCoords);
            SEntMan.DeleteEntity(PolymorphPlayer(originalUid, Polymorph));
        });
        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() => Assert.That(SEntMan.Deleted(originalUid), "the original came back with nobody in it"));
    }

    /// <summary>
    ///     The round's end takes everyone out of their bodies, which mustn't leave a timer for the next one.
    /// </summary>
    [Test]
    public async Task ARestartedRoundLeavesNoTimer([Values] bool alwaysStart)
    {
        var (_, session) = await SetUpBodyAsync(alwaysStart, connected: false);

        await Server.WaitPost(() => SEntMan.System<GameTicker>().RestartRound());
        await Server.WaitRunTicks(3);

        await Server.WaitAssertion(() => Assert.That(IsPending(session), Is.False, "a timer outlived its round"));
    }
}
