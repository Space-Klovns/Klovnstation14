#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server.Antag;
using Content.Shared.Antag;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>What a clone wears, who may be picked as an antagonist, and what the lobby offers.</summary>
[TestFixture]
public sealed class KsDeathmatchCloneTest : KsDeathmatchTestBase
{
    private readonly ProtoId<KsDeathmatchLoadoutPrototype> _officer = "KsDeathmatchOfficer";
    private readonly ProtoId<KsDeathmatchLoadoutPrototype> _brawler = "KsDeathmatchBrawler";

    [Test]
    public async Task AClonesLoadoutIsTheOneThePlayerPickedAndItIsNoAntagCandidate()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatch(fighters, arena: null, loadouts: new string?[] { _officer.Id, null });
        var clone = CloneOf(fighters[0]);

        await Server.WaitAssertion(() =>
        {
            var inventory = Server.EntMan.System<InventorySystem>();
            var gear = Server.ProtoMan.Index(Server.ProtoMan.Index(_officer).Gear);
            Assert.That(inventory.TryGetSlotEntity(clone, "pocket1", out var pocket), Is.True);
            Assert.That(Server.EntMan.GetComponent<MetaDataComponent>(pocket!.Value).EntityPrototype!.ID, Is.EqualTo(gear.Equipment["pocket1"].Id));

            // Control: the same kind of body without the lent-body marker is a candidate for something.
            var antags = Server.EntMan.System<AntagSelectionSystem>();
            var control = Server.EntMan.SpawnEntity(null, map.GridCoords);
            Server.EntMan.AddComponent<HumanoidProfileComponent>(control);
            var def = Server.ProtoMan.EnumeratePrototypes<AntagSpecifierPrototype>().First(candidate => antags.IsEntityValid(control, candidate));
            Assert.That(antags.IsEntityValid(clone, def), Is.False, "a lent body is never made an antagonist");
        });
    }

    [Test]
    public async Task TheLobbyOffersEveryArenaAndTheLoadoutsOfTheChosenOneWithTheirGear()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await Server.WaitPost(() =>
        {
            var host = fighters[0].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            var options = Server.EntMan.System<KsMinigameOptionsSystem>();

            var mapOption = options.GetOptions(lobby).Single(option => option.Id == KsDeathmatchSystem.MapOption);
            Assert.That(mapOption.Scope, Is.EqualTo(KsMinigameOptionScope.Host));
            Assert.That(mapOption.Choices.Select(choice => choice.Value),
                Is.EquivalentTo(Server.ProtoMan.EnumeratePrototypes<KsDeathmatchMapPrototype>().Select(proto => proto.ID)));
            Assert.That(mapOption.Choices.All(choice => choice.Description != null), Is.True);

            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, QuickArena), Is.Null);
            var loadoutOption = options.GetOptions(lobby).Single(option => option.Id == KsDeathmatchSystem.LoadoutOption);
            Assert.That(loadoutOption.Scope, Is.EqualTo(KsMinigameOptionScope.Player));
            Assert.That(loadoutOption.Choices.Select(choice => choice.Value),
                Is.EquivalentTo(Server.ProtoMan.Index(QuickArena).Loadouts.Select(id => id.Id)), "only the chosen arena's loadouts");
            foreach (var choice in loadoutOption.Choices)
            {
                Assert.That(choice.PreviewGear, Is.EqualTo(Server.ProtoMan.Index<KsDeathmatchLoadoutPrototype>(choice.Value).Gear),
                    "the lobby previews the gear the loadout starts with");
            }

            Assert.That(options.GetLimits(lobby).Max, Is.EqualTo(KsMinigamePrototype.UnlimitedPlayers), "no map caps the lobby any more");
        });
    }
}
