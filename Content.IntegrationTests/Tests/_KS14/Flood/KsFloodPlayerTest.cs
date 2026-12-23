#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Actions;
using Content.Client._KS14.ChatLine;
using Content.Client.UserInterface.Systems.Actions.Controls;
using Content.Client.UserInterface.Systems.Chat;
using Content.Server.Ghost;
using Content.Server.NPC.HTN;
using Content.Server.Roles.Jobs;
using Content.Server._KS14.Flood.Infection;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.CombatMode;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Roles;
using Content.Shared.Weapons.Melee;
using Robust.Client.UserInterface;
using Robust.Shared.Audio.Components;
using Robust.Shared.ContentPack;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using ClientActionsSystem = Content.Client.Actions.ActionsSystem;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// What a player is told and keeps as the Flood takes their body.
/// </summary>
public sealed class KsFloodPlayerTest : KsFloodActionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private static readonly EntProtoId Infector = "KsFloodInfector";
    private static readonly EntProtoId Combat = "KsFloodCombat";
    private static readonly ProtoId<JobPrototype> Job = "Passenger";

    private readonly EntProtoId _constructorPrototype = "KsFloodConstructor";

    private const string JoinSound = "/Audio/_KS14/Flood/join.ogg";

    private static readonly ResPath LayoutPath = new("/ks14_action_layout.json");

    [Test]
    public async Task JoiningTheFloodGreetsWithItsGoalAndNotTheJob()
    {
        EntityUid mindUid = default;
        await Server.WaitAssertion(() =>
        {
            mindUid = GiveMind();
            SEntMan.System<JobSystem>().MindAddJob(mindUid, Job);
        });
        await RunTicks(10);

        var lines = 0;
        var messages = 0;
        await Client.WaitPost(() =>
        {
            lines = CEntMan.System<KsChatLineSystem>().LinesReceived;
            messages = ChatHistory().Count;
        });

        await Server.WaitPost(() =>
        {
            var form = SEntMan.SpawnAtPosition(Combat, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            SEntMan.RemoveComponent<HTNComponent>(form);
            SEntMan.System<SharedMindSystem>().TransferTo(mindUid, form);
        });
        await RunTicks(15);

        await Client.WaitAssertion(() =>
        {
            var loc = Client.ResolveDependency<ILocalizationManager>();
            var jobName = Client.ResolveDependency<IPrototypeManager>().Index(Job).LocalizedName;
            var newMessages = ChatHistory().Skip(messages).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(CEntMan.System<KsChatLineSystem>().LinesReceived, Is.EqualTo(lines + 1),
                    "The player was not greeted as they joined.");
                Assert.That(newMessages, Has.Some.EqualTo(loc.GetString("ks-flood-greeting")));
                Assert.That(newMessages, Has.None.Contains(jobName).IgnoreCase, "The job greeting was sent again.");
            });
        });
    }

    private int CountHeard(string path)
    {
        var count = 0;
        var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out _, out var audioComponent))
        {
            if (audioComponent.FileName == path)
                count++;
        }

        return count;
    }

    // A constructor in a hive with no overseer is also offered leadership, which must not sound like joining.
    [Test]
    public async Task BecomingAConstructorSoundsTheJoinSoundOnce()
    {
        EntityUid mindUid = default;
        await Server.WaitAssertion(() => mindUid = GiveMind());
        await RunTicks(10);

        await Server.WaitPost(() =>
        {
            var form = SEntMan.SpawnAtPosition(_constructorPrototype, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            SEntMan.RemoveComponent<HTNComponent>(form);
            SEntMan.System<SharedMindSystem>().TransferTo(mindUid, form);
        });
        await RunTicks(5);

        await Client.WaitAssertion(() => Assert.That(CountHeard(JoinSound), Is.EqualTo(1)));
    }

    [Test]
    public async Task GhostedHostComesBackInItsNewForm()
    {
        EntityUid mindUid = default;
        await Server.WaitAssertion(() =>
        {
            mindUid = GiveMind();
            SEntMan.System<MobStateSystem>().ChangeMobState(SPlayer, MobState.Dead);
            Assert.That(SEntMan.System<GhostSystem>().OnGhostAttempt(mindUid, canReturnGlobal: true), Is.True);
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ServerSession.AttachedEntity, Is.Not.EqualTo(SPlayer), "The player never ghosted.");
            var infector = SEntMan.SpawnAtPosition(Infector, SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates);
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<KsFloodConversionSystem>().Convert(
                (infector, SEntMan.GetComponent<KsFloodInfectorComponent>(infector)), SPlayer);
        });
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            var form = SEntMan.GetComponent<MindComponent>(mindUid).OwnedEntity;
            Assert.That(SEntMan.HasComponent<KsFloodFormComponent>(form), Is.True, "The host was not converted.");
            Assert.That(ServerSession.AttachedEntity, Is.EqualTo(form), "The player was left in the ghost.");
        });
    }

    [Test]
    public async Task ShakeOffJoinsTheEndOfTheBarWhateverTheSavedLayout()
    {
        var userData = Client.ResolveDependency<IResourceManager>().UserData;
        var others = new List<string>();
        try
        {
            // A layout saved by an earlier latch, with shake-off dragged to the first slot.
            await Client.WaitAssertion(() =>
            {
                var actions = CEntMan.System<ClientActionsSystem>();
                others = actions.GetClientActions()
                    .Where(action => action.Comp.AutoPopulate)
                    .Select(action => CEntMan.GetComponent<MetaDataComponent>(action.Owner).EntityPrototype!.ID)
                    .ToList();
                Assert.That(others, Is.Not.Empty, "The test needs another action to come before shake-off.");

                var identities = others.Prepend("KsFloodActionResist")
                    .Select(id => new KsSavedActionIdentity { ActionPrototype = id })
                    .ToList();
                var configuration = new KsActionBarConfiguration
                {
                    KnownActions = identities,
                    Entries = identities.Select(id => new KsActionBarConfigurationEntry { Action = id }).ToList(),
                };

                using (var writer = userData.OpenWriteText(LayoutPath))
                {
                    writer.Write(KsActionBarConfigurationJson.Serialize(configuration));
                }

                actions.UnlinkAllActions();
                actions.LinkAllActions();
            });

            await Server.WaitAssertion(() =>
            {
                var position = SEntMan.GetComponent<TransformComponent>(SPlayer).Coordinates;
                var infector = SEntMan.SpawnAtPosition(Infector, position.Offset(new Vector2(0.4f, 0f)));
                SEntMan.RemoveComponent<HTNComponent>(infector);
                SEntMan.System<SharedCombatModeSystem>().SetInCombatMode(infector, true);
                var weapon = SEntMan.GetComponent<MeleeWeaponComponent>(infector);
                Assert.That(SEntMan.System<SharedMeleeWeaponSystem>().AttemptLightAttack(
                    infector, infector, weapon, SPlayer), Is.True);
            });
            await RunTicks(10);

            await Client.WaitAssertion(() =>
            {
                var bar = new List<string>();
                AddBarActions(Client.ResolveDependency<IUserInterfaceManager>().RootControl, bar);
                Assert.That(bar, Is.EqualTo(others.Append("KsFloodActionResist")),
                    "Shake-off should come last, and move no other action.");
            });
        }
        finally
        {
            await Client.WaitPost(() => userData.Delete(LayoutPath));
        }
    }

    // InteractionTest attaches its player without a mind, which everyone in a round has.
    private EntityUid GiveMind()
    {
        var minds = SEntMan.System<SharedMindSystem>();
        var mind = minds.CreateMind(ServerSession.UserId);
        minds.TransferTo(mind, SPlayer);
        return mind;
    }

    private List<string> ChatHistory()
        => Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History
            .Select(entry => entry.Msg.Message)
            .ToList();

    private void AddBarActions(Control control, List<string> into)
    {
        if (control is ActionButton { Parent: ActionButtonContainer, Action: { } action })
            into.Add(CEntMan.GetComponent<MetaDataComponent>(action.Owner).EntityPrototype!.ID);

        foreach (var child in control.Children)
        {
            AddBarActions(child, into);
        }
    }
}
