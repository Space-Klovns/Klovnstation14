#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.Cargo.Systems;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The tally board and the round end text, checked against the ledger.
/// </summary>
public sealed partial class KsRaidTraderTest
{
    /// <summary>
    ///     The board shows the best of the ledger, and the round end text all of it, both best first.
    /// </summary>
    [Test]
    public async Task BoardAndRoundEndMatchLedger()
    {
        await SetUpWorld();
        EntityUid boardUid = default;
        await Server.WaitPost(() =>
        {
            boardUid = SSpawnAtPosition(_boardProto, _map.GridCoords);
        });
        await Pair.RunTicksSync(5);

        var clientBoardUid = Pair.ToClientUid(boardUid);
        await Client.WaitAssertion(() =>
        {
            var emptyText = Client.ResolveDependency<ILocalizationManager>().GetString("ks-extraction-board-empty");
            Assert.That(CEntMan.GetComponent<Content.Client.MapText.MapTextComponent>(clientBoardUid).CachedText,
                Is.EqualTo(emptyText), "an empty ledger shows its own text");
        });

        (string Name, int Score)[] scores = [("Zed", 1280), ("Amy", 1280), ("Bob", 50), ("Cy", 20)];
        await Server.WaitAssertion(() =>
        {
            var scoring = SEntMan.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            var ownership = SEntMan.System<KsRaidOwnershipSystem>();

            // Two tie, so the name decides; the fourth does not fit the board.
            foreach (var (name, score) in scores)
            {
                var bodyUid = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, _map.GridCoords);
                SEntMan.System<MetaDataSystem>().SetEntityName(bodyUid, name);
                ownership.SetOwner(bodyUid, new NetUserId(Guid.NewGuid()));
                scoring.AddScore(ledger, (bodyUid, SEntMan.GetComponent<KsRaidBodyComponent>(bodyUid)), score);
            }
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<Content.Client.MapText.MapTextComponent>(clientBoardUid).CachedText,
                Is.EqualTo("1. Amy  1280\n2. Zed  1280\n3. Bob  50"), "the board does not match the ledger");
        });

        await Server.WaitAssertion(() =>
        {
            var ev = new RoundEndTextAppendEvent();
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ev);

            foreach (var (name, score) in scores)
            {
                Assert.That(ev.Text, Does.Match($@"\b{name}\b.*\b{score}\b"), $"the round end text does not give {name}'s score");
            }

            Assert.That(ev.Text, Does.Match(@"(?s)\bAmy\b.*\bZed\b.*\bBob\b.*\bCy\b"), "the round end text lists the highest score first, and a tie by name");
        });
    }
}
