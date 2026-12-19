#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.MysteryBox;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MysteryBox;

/// <summary>
///     Opening the mystery box and claiming its prize run on the clicking client ahead of the server: a real click, with
///         the client well in front, and no state the server sent before it saw the click may take the change back.
/// </summary>
[TestOf(typeof(KsSharedMysteryBoxSystem))]
public sealed class KsMysteryBoxPredictionTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestPredictedMysteryPrize
  components:
  - type: Item
  - type: Sprite

- type: entity
  id: KsTestPredictedMysteryBox
  parent: KsBaseMysteryBox
  components:
  - type: KsMysteryBox
    prizes:
    - KsTestPredictedMysteryPrize
";

    private readonly EntProtoId _box = "KsTestPredictedMysteryBox";
    private readonly EntProtoId _prize = "KsTestPredictedMysteryPrize";

    /// <summary>
    ///     Ticks to watch the client after a click: well past the round trip at the tick bias set below.
    /// </summary>
    private const int Ticks = 30;

    private async Task Click()
    {
        await SetKey(EngineKeyFunctions.Use, BoundKeyState.Down);
        await SetKey(EngineKeyFunctions.Use, BoundKeyState.Up);
    }

    [Test]
    public async Task OpeningAndClaimingArePredicted()
    {
        // Well ahead of the server, so states the server sent before it saw the click are applied after the client ran it.
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, 4));

        await SpawnTarget(_box);
        var serverBox = Comp<KsMysteryBoxComponent>();
        var clientUid = CTarget!.Value;
        KsMysteryBoxComponent ClientBox() => CEntMan.GetComponent<KsMysteryBoxComponent>(clientUid);

        // Open.
        await Click();
        Assert.That(serverBox.State, Is.EqualTo(KsMysteryBoxState.Standby), "The server has already run, so this isn't testing the client's prediction.");
        Assert.That(ClientBox().State, Is.EqualTo(KsMysteryBoxState.Choosing), "Opening the box wasn't predicted.");

        // A frame on the client alone, so no state from the server can have shown the open box.
        await Client.WaitRunTicks(1);
        Assert.That(ClientBox().PrizeProp, Is.Not.Null, "The predicted open showed no prize rising from the box.");

        // A tick at a time, so a failure names the tick it happened on.
        for (var tick = 0; tick < Ticks; tick++)
        {
            Assert.That(ClientBox().State, Is.EqualTo(KsMysteryBoxState.Choosing), $"The client's box closed again on tick {tick}.");
            await RunTicks(1);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serverBox.State, Is.EqualTo(KsMysteryBoxState.Choosing), "The server never ran the click.");
            Assert.That(ClientBox().ActivatedAt, Is.EqualTo(serverBox.ActivatedAt), "The client opened the box on another tick than the server.");
            Assert.That(ClientBox().Rolls, Is.EqualTo(serverBox.Rolls), "The server's rolls never reached the client.");
        }

        // Claim, once the prize is presented.
        await RunSeconds((float)serverBox.ChooseDuration.TotalSeconds);
        Assert.That(KsSharedMysteryBoxSystem.IsClaimable(serverBox.State), Is.True);

        await Click();
        Assert.That(KsSharedMysteryBoxSystem.IsClaimable(serverBox.State), Is.True, "The server has already run, so this isn't testing the client's prediction.");
        Assert.That(ClientBox().State, Is.EqualTo(KsMysteryBoxState.CoolingDown), "Claiming the prize wasn't predicted.");

        for (var tick = 0; tick < Ticks; tick++)
        {
            Assert.That(ClientBox().State, Is.EqualTo(KsMysteryBoxState.CoolingDown), $"The client's box opened again on tick {tick}.");
            await RunTicks(1);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(serverBox.State, Is.EqualTo(KsMysteryBoxState.CoolingDown), "The server never ran the claim.");
            Assert.That(ClientBox().ReadyAt, Is.EqualTo(serverBox.ReadyAt), "The client closed the box on another tick than the server.");

            var held = HandSys.GetActiveItem((SPlayer, Hands));
            Assert.That(held, Is.Not.Null, "The server never gave the prize.");
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(held!.Value).EntityPrototype?.ID, Is.EqualTo(_prize.Id));
        }
    }

    /// <summary>
    ///     The server leaves the opener out of its jingle, so the opener hears only their client's predicted copy: when the
    ///         box closes without their claim (someone else took the prize), that copy must stop with it.
    /// </summary>
    [Test]
    public async Task TheOpenersJingleStopsWhenTheBoxClosesWithoutThem()
    {
        await SpawnTarget(_box);
        var serverBox = Comp<KsMysteryBoxComponent>();
        var clientUid = CTarget!.Value;
        KsMysteryBoxComponent ClientBox() => CEntMan.GetComponent<KsMysteryBoxComponent>(clientUid);

        await Click();
        await RunTicks(5);
        var jingle = ClientBox().JingleAudio;
        Assert.That(jingle, Is.Not.Null, "the opener's client played no jingle of its own");
        Assert.That(serverBox.State, Is.EqualTo(KsMysteryBoxState.Choosing));

        // Left unclaimed until it expires: closed by the server with no input of the opener's, as a claim by another
        //      player would.
        var openFor = serverBox.ChooseDuration + serverBox.PresentDuration + serverBox.ExpireDuration;
        await RunSeconds((float)openFor.TotalSeconds + 0.5f);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ClientBox().State, Is.EqualTo(KsMysteryBoxState.CoolingDown));
            Assert.That(ClientBox().JingleAudio, Is.Null, "the client still holds the jingle");
            Assert.That(CEntMan.Deleted(jingle!.Value) || CEntMan.IsQueuedForDeletion(jingle.Value), Is.True,
                "the opener's jingle kept playing after the box closed without them");
        }
    }
}
