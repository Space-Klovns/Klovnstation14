#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Strip.Components;
using Robust.Shared;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The refusal as the owner's client predicts it, with no account ids sent.
/// </summary>
public sealed partial class KsRaidOwnershipTest
{
    /// <summary>
    ///     No account id reaches a client, its own included, yet its client still predicts the refusal from what it is
    ///         told: which bodies are its player's, and which items one of them held. Asked again after the player moves
    ///         to a new body, since that is when a per-player answer would go stale.
    /// </summary>
    [Test]
    public async Task ClientIsSentNoAccountIdsAndStillPredictsTheRefusal()
    {
        var session = ServerSession!;
        var map = await Pair.CreateTestMap();
        EntityUid a3 = default;
        EntityUid oldBodysItem = default;
        EntityUid otherPlayersItem = default;
        EntityUid secondBodysItem = default;

        await Server.WaitPost(() =>
        {
            _a1 = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, map.GridCoords);
            _a2 = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, map.GridCoords);
            a3 = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, map.GridCoords);
            _b = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, map.GridCoords);
            foreach (var bodyUid in new[] { _a1, _a2, a3, _b })
            {
                SEntMan.System<SharedGodmodeSystem>().EnableGodmode(bodyUid);
            }

            var ownership = SEntMan.System<KsRaidOwnershipSystem>();
            ownership.SetOwner(_a1, session.UserId);
            ownership.SetOwner(_a2, session.UserId);
            ownership.SetOwner(_b, new NetUserId(Guid.NewGuid()));

            oldBodysItem = SSpawnAtPosition(_itemPrototype, map.GridCoords);
            otherPlayersItem = SSpawnAtPosition(_itemPrototype, map.GridCoords);
            secondBodysItem = SSpawnAtPosition(_itemPrototype, map.GridCoords);
            ownership.Stamp(oldBodysItem, (_a1, SEntMan.GetComponent<KsRaidBodyComponent>(_a1)));
            ownership.Stamp(otherPlayersItem, (_b, SEntMan.GetComponent<KsRaidBodyComponent>(_b)));
            ownership.Stamp(secondBodysItem, (_a2, SEntMan.GetComponent<KsRaidBodyComponent>(_a2)));

            Server.PlayerMan.SetAttachedEntity(session, _a2);
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            foreach (var bodyUid in new[] { _a1, _a2, _b })
            {
                Assert.That(CEntMan.GetComponent<KsRaidBodyComponent>(Pair.ToClientUid(bodyUid)).UserId, Is.EqualTo(default(NetUserId)),
                    "a body's account id reached the client");
            }

            foreach (var itemUid in new[] { oldBodysItem, otherPlayersItem, secondBodysItem })
            {
                Assert.That(CEntMan.GetComponent<KsRaidLastHolderComponent>(Pair.ToClientUid(itemUid)).UserId, Is.EqualTo(default(NetUserId)),
                    "an item's last holder's account id reached the client");
            }

            var hands = CEntMan.System<SharedHandsSystem>();
            var ownership = CEntMan.System<KsRaidOwnershipSystem>();
            var clientA1 = Pair.ToClientUid(_a1);
            var clientA2 = Pair.ToClientUid(_a2);
            var clientB = Pair.ToClientUid(_b);

            Assert.That(hands.CanPickupAnyHand(clientA2, Pair.ToClientUid(oldBodysItem), checkActionBlocker: false), Is.False,
                "the client doesn't predict the refusal of its old body's item");
            Assert.That(hands.CanPickupAnyHand(clientA2, Pair.ToClientUid(otherPlayersItem), checkActionBlocker: false),
                "the client predicts a refusal of another player's item");
            Assert.That(hands.CanPickupAnyHand(clientA2, Pair.ToClientUid(secondBodysItem), checkActionBlocker: false),
                "the client predicts a refusal of its own body's item");
            Assert.That(ownership.IsOtherSelf(clientA2, (clientA1, CEntMan.GetComponent<KsRaidBodyComponent>(clientA1))),
                "the client doesn't know its old body is its own");
            Assert.That(ownership.IsOtherSelf(clientA2, (clientB, CEntMan.GetComponent<KsRaidBodyComponent>(clientB))), Is.False,
                "the client takes another player's body for its own");
        });

        // A new body: nothing about the old ones is sent again, and the answers still hold for the new one.
        await Server.WaitPost(() =>
        {
            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(a3, session.UserId);
            Server.PlayerMan.SetAttachedEntity(session, a3);
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var hands = CEntMan.System<SharedHandsSystem>();
            var clientA3 = Pair.ToClientUid(a3);

            Assert.That(hands.CanPickupAnyHand(clientA3, Pair.ToClientUid(secondBodysItem), checkActionBlocker: false), Is.False,
                "after a change of body, the client doesn't predict the refusal of its previous body's item");
            Assert.That(hands.CanPickupAnyHand(clientA3, Pair.ToClientUid(otherPlayersItem), checkActionBlocker: false),
                "after a change of body, the client predicts a refusal of another player's item");
        });
    }
}
