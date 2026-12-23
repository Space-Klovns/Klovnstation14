#nullable enable
using System.Linq;
using Content.Client._KS14.ChatLine;
using Content.Client._KS14.Flood.Infection;
using Content.Client.Popups;
using Content.Server._KS14.Flood.Hive;
using Content.Server._KS14.Flood.Infection;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.Popups;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// What a player is shown, told and played by the Flood.
/// </summary>
public abstract class KsFloodNoticeTest : KsFloodActionTest
{
    protected const string WarningSound = "/Audio/Effects/demon_attack1.ogg";
    protected const string OverseerLostSound = "/Audio/Effects/demon_dies.ogg";

    protected int Lines => CEntMan.System<KsChatLineSystem>().LinesReceived;
    protected string LastLine => CEntMan.System<KsChatLineSystem>().LastWrappedMessage;
    protected KsFloodLatchedOverlaySystem Vision => CEntMan.System<KsFloodLatchedOverlaySystem>();

    protected string Localized(string id)
        => Client.ResolveDependency<ILocalizationManager>().GetString(id);

    protected bool HasPopup(string text, PopupType type)
        => CEntMan.System<PopupSystem>().WorldLabels.Any(label => label.Text == text && label.Type == type);

    protected bool Hears(string path)
    {
        var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out _, out var audioComponent))
        {
            if (audioComponent.FileName == path)
                return true;
        }

        return false;
    }
}

[TestOf(typeof(KsFloodInfectionEffectsSystem))]
public sealed class KsFloodLatchFeedbackTest : KsFloodNoticeTest
{
    protected override string PlayerPrototype => "MobHuman";

    private readonly EntProtoId _humanPrototype = "MobHuman";
    private readonly EntProtoId _infectorPrototype = "KsFloodInfector";

    private async Task<EntityUid> Latch(EntityUid hostUid)
    {
        EntityUid infectorUid = default;
        await Server.WaitAssertion(() =>
        {
            infectorUid = SEntMan.SpawnAtPosition(_infectorPrototype, SEntMan.GetCoordinates(PlayerCoords));
            SEntMan.RemoveComponent<HTNComponent>(infectorUid);
            Assert.That(SEntMan.System<Content.Server._KS14.Flood.Infection.KsFloodInfectorSystem>()
                .TryLatch((infectorUid, SEntMan.GetComponent<KsFloodInfectorComponent>(infectorUid)), hostUid), Is.True);
        });
        await RunTicks(5);
        return infectorUid;
    }

    [Test]
    public async Task TheHostCannotMissItUntilReleased()
    {
        var infectorUid = await Latch(SPlayer);

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(HasPopup(Localized("ks-flood-latched"), PopupType.LargeCaution), Is.True, "No large popup.");
                Assert.That(Lines, Is.EqualTo(1), "No chat line.");
                Assert.That(LastLine, Does.Contain("#FF4040").And.Contain("Shake off the sac"));
                Assert.That(Hears(WarningSound), Is.True, "No warning sound.");
                Assert.That(Vision.TryGetVision(out _), Is.True, "Nothing on screen.");
            });
        });

        // Long enough for a bite.
        await RunSeconds(2.5f);
        await Client.WaitAssertion(() => Assert.That(Vision.BitesFelt, Is.GreaterThan(0), "The bite was not felt."));

        await Server.WaitPost(() => SEntMan.DeleteEntity(infectorUid));
        await RunTicks(10);
        var bites = 0;
        await Client.WaitAssertion(() =>
        {
            Assert.That(Vision.TryGetVision(out _), Is.False, "Still on screen after release.");
            bites = Vision.BitesFelt;
        });
        await RunSeconds(2.5f);
        await Client.WaitAssertion(() => Assert.That(Vision.BitesFelt, Is.EqualTo(bites)));
    }

    [Test]
    public async Task OnlookersSeeItHappen()
    {
        EntityUid otherUid = default;
        await Server.WaitPost(() => otherUid = SEntMan.SpawnAtPosition(_humanPrototype, SEntMan.GetCoordinates(PlayerCoords)));
        await RunTicks(5);
        await Latch(otherUid);

        await Client.WaitAssertion(() =>
        {
            var labels = CEntMan.System<PopupSystem>().WorldLabels;
            Assert.Multiple(() =>
            {
                Assert.That(labels.Any(label => label.Type == PopupType.MediumCaution && label.Text.Contains("latches onto")),
                    Is.True, "An onlooker saw nothing.");
                Assert.That(Lines, Is.Zero);
                Assert.That(Hears(WarningSound), Is.False);
                Assert.That(Vision.TryGetVision(out _), Is.False);
            });
        });
    }
}

[TestOf(typeof(KsFloodLeadershipSystem))]
public sealed class KsFloodOverseerLostFeedbackTest : KsFloodNoticeTest
{
    protected override string PlayerPrototype => "KsFloodConstructor";

    private readonly EntProtoId _humanPrototype = "MobHuman";
    private readonly EntProtoId _overseerPrototype = "KsFloodOverseer";

    [Test]
    public async Task MembersAreTold()
    {
        await LoseOverseer();
        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(HasPopup(Localized("ks-flood-overseer-dead"), PopupType.LargeCaution), Is.True, "No large popup.");
                Assert.That(
                    CEntMan.System<PopupSystem>().WorldLabels.Any(label => label.Text == Localized("ks-flood-lost")),
                    Is.False,
                    "Drawn over the large popup.");
                Assert.That(LastLine, Does.Contain("#D45CFF"), "No chat line in its own colour.");
                Assert.That(Hears(OverseerLostSound), Is.True, "No sound.");
            });
        });
    }

    [Test]
    public async Task NobodyElseIsTold()
    {
        await Server.WaitPost(() =>
        {
            var humanUid = SEntMan.SpawnAtPosition(_humanPrototype, SEntMan.GetCoordinates(PlayerCoords));
            Server.PlayerMan.SetAttachedEntity(ServerSession, humanUid);
        });
        await RunTicks(10);
        var lines = 0;
        await Client.WaitPost(() => lines = Lines);

        await LoseOverseer();
        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(HasPopup(Localized("ks-flood-overseer-dead"), PopupType.LargeCaution), Is.False);
                Assert.That(Lines, Is.EqualTo(lines));
                Assert.That(Hears(OverseerLostSound), Is.False);
            });
        });
    }

    private async Task LoseOverseer()
    {
        EntityUid overseerUid = default;
        await Server.WaitPost(() => overseerUid = SEntMan.SpawnAtPosition(_overseerPrototype, SEntMan.GetCoordinates(PlayerCoords)));
        await RunSeconds(1.5f);
        await Server.WaitPost(() => SEntMan.DeleteEntity(overseerUid));
        await RunTicks(10);
    }
}
