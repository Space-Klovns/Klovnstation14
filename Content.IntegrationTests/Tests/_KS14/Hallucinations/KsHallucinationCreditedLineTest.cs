#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Hallucinations;
using Content.Server._KS14.Language;
using Content.Shared._KS14.Language;
using Content.Server.Administration.Logs;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Dataset;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Hallucinations;

/// <summary>
///     A line credited to a real player is only sent when someone nearby could have said it, and is admin logged.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPrivateHallucinationSystem))]
public sealed class KsHallucinationCreditedLineTest : KsHallucinationTestBase
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = false, AdminLogsEnabled = true };

    private readonly ProtoId<LocalizedDatasetPrototype> _lines = "SpaceVillainVerbsFight";
    private readonly ProtoId<KsLanguagePrototype> _language = "KsLangVox";

    [Test]
    public async Task CreditsOnlyAnEligibleSpeakerAndLogsIt()
    {
        await SetUpMapsAsync();
        var speakerSession = await Server.AddDummySession("KsCreditedSpeaker");
        var target = await SpawnAsync(At(Zone), ServerSession);

        await SendAsync(expected: false, "nobody else is there");

        var muted = await SpawnAsync(At(Zone, 0.2f), speakerSession, "KsHallucinationTestMutedMob");
        await SendAsync(expected: false, "the other player is mute");

        var speaker = await SpawnAsync(At(Zone, 30f), speakerSession);
        await Server.WaitPost(() => SEntMan.DeleteEntity(muted));
        await SendAsync(expected: false, "the other player is out of earshot");

        await MoveAsync(speaker, At(Zone, 0.2f));
        await SetStateAsync(speaker, MobState.Dead);
        await SendAsync(expected: false, "the other player is dead");
        Assert.That(Received, Is.Empty, "a refused send sent something");

        await SetStateAsync(speaker, MobState.Alive);
        await SendAsync(expected: true, "the other player is alive and near");

        var message = Received.Single();
        var line = message.Line!.Value;
        Assert.Multiple(() =>
        {
            Assert.That(message.Speaker?.Entity, Is.EqualTo(SEntMan.GetNetEntity(speaker)));
            Assert.That(SProtoMan.Index(_lines).Values, Does.Contain(line.Id));
        });

        var adminLogManager = Server.ResolveDependency<IAdminLogManager>();
        var filter = new LogFilter { Search = "Private hallucination" };
        await PoolManager.WaitUntil(Server, async () => (await adminLogManager.CurrentRoundLogs(filter)).Count > 0);

        var log = (await adminLogManager.CurrentRoundLogs(filter)).Single();
        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(log.Type, Is.EqualTo(LogType.Chat));
                Assert.That(log.Message, Does.Contain("never spoken"));
                Assert.That(log.Message, Does.Contain(line.Id));
                Assert.That(log.Message, Does.Contain(Server.ResolveDependency<ILocalizationManager>().GetString(line)));
                Assert.That(log.Players, Does.Contain(ServerSession!.UserId.UserId), "the target is not named");
                Assert.That(log.Players, Does.Contain(speakerSession.UserId.UserId), "the credited player is not named");
            });
        });

        async Task SendAsync(bool expected, string because)
        {
            await Server.WaitAssertion(() =>
                Assert.That(SEntMan.System<KsPrivateHallucinationSystem>().TrySend(ServerSession!, CreditedLine), Is.EqualTo(expected), because));
            await Pair.RunTicksSync(5);
        }
    }

    [Test]
    public async Task ASpeakerTheTargetCannotUnderstandIsNotCredited()
    {
        await SetUpMapsAsync();
        var speakerSession = await Server.AddDummySession("KsForeignSpeaker");
        var target = await SpawnAsync(At(Zone), ServerSession);
        var speaker = await SpawnAsync(At(Zone, 0.2f), speakerSession);
        await Server.WaitPost(() =>
        {
            var languageSystem = SEntMan.System<KsLanguageSystem>();
            languageSystem.AddKnowledge(speaker, [_language], [_language]);
            languageSystem.SetCurrentLanguage(speaker, _language);
        });

        await SendAsync(expected: false, "the target would hear the other player scrambled");

        await Server.WaitPost(() => SEntMan.System<KsLanguageSystem>().AddKnowledge(target, [], [_language]));
        await SendAsync(expected: true, "the target understands the other player");

        async Task SendAsync(bool expected, string because)
        {
            await Server.WaitAssertion(() =>
                Assert.That(SEntMan.System<KsPrivateHallucinationSystem>().TrySend(ServerSession!, CreditedLine), Is.EqualTo(expected), because));
            await Pair.RunTicksSync(5);
        }
    }

    private async Task SetStateAsync(EntityUid uid, MobState state)
    {
        await Server.WaitPost(() =>
            SEntMan.System<MobStateSystem>().ChangeMobState(uid, state, SEntMan.GetComponent<MobStateComponent>(uid)));
        await Pair.RunTicksSync(1);
    }
}
