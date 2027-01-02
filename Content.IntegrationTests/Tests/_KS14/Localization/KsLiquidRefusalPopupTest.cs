#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Localization;

/// <summary>
///     Being told why liquid won't go in or come out is localized by the player who sees it, not formatted in the server's
///         English beside the client's own.
/// </summary>
[TestOf(typeof(SolutionTransferSystem))]
public sealed class KsLiquidRefusalPopupTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string ClosedMessage = "openable-component-try-use-closed";

    private static readonly EntProtoId Human = "MobHuman";
    private readonly EntProtoId _sprayer = "KsLiquidRefusalTestSprayer";
    private readonly EntProtoId _bottle = "KsLiquidRefusalTestBottle";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsLiquidRefusalTestSprayer
  categories: [ HideSpawnMenu ]
  components:
  - type: Solution
    id: spray
    solution:
      maxVol: 100
      reagents:
      - ReagentId: Water
        Quantity: 50
  - type: Spray
    spraySound:
      path: /Audio/Effects/spray2.ogg
  - type: ItemToggle
  - type: SpraySafety

- type: entity
  id: KsLiquidRefusalTestBottle
  categories: [ HideSpawnMenu ]
  name: bottle
  components:
  - type: Solution
    id: drink
    solution:
      maxVol: 100
      reagents:
      - ReagentId: Water
        Quantity: 50
  - type: Openable
";

    public enum Refusal
    {
        SprayWithSafetyOn,
        RefillWithSafetyOn,
        PourFromClosedBottle,
    }

    [Test]
    public async Task ARefusalShowsOnceInThePlayersLanguage([Values] Refusal refusal)
    {
        var map = await Pair.CreateTestMap();
        var userUid = EntityUid.Invalid;
        var sprayerUid = EntityUid.Invalid;
        var bottleUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            userUid = SEntMan.SpawnEntity(Human, map.GridCoords);
            sprayerUid = SEntMan.SpawnEntity(_sprayer, map.GridCoords);
            bottleUid = SEntMan.SpawnEntity(_bottle, map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
        });
        await RunUntilSynced();

        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.ClientLocale, "ru-RU"));

        var expected = "";
        await Client.WaitPost(() =>
        {
            var localization = Client.ResolveDependency<ILocalizationManager>();
            expected = refusal == Refusal.PourFromClosedBottle
                ? localization.GetString(ClosedMessage, ("owner", CEntMan.GetEntity(SEntMan.GetNetEntity(bottleUid))))
                : localization.GetString(CEntMan.GetComponent<SpraySafetyComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(sprayerUid))).Popup);
        });

        // Only on the server, so that a popup the client shows is the server's.
        await Server.WaitPost(() => Refuse(refusal, userUid, sprayerUid, bottleUid));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var labels = CEntMan.System<Content.Client.Popups.PopupSystem>().WorldLabels.Select(label => label.Text).ToList();
            Assert.That(labels, Is.EqualTo(new[] { expected }));
            Assert.That(expected.Any(letter => letter is >= 'а' and <= 'я'), "precondition: the message has a Russian translation");
        });
    }

    private void Refuse(Refusal refusal, EntityUid userUid, EntityUid sprayerUid, EntityUid bottleUid)
    {
        if (refusal == Refusal.SprayWithSafetyOn)
        {
            var aimedAt = SEntMan.System<SharedTransformSystem>().GetMapCoordinates(sprayerUid).Offset(new System.Numerics.Vector2(0f, 2f));
            SEntMan.System<SpraySystem>().Spray((sprayerUid, SEntMan.GetComponent<SprayComponent>(sprayerUid)), aimedAt, userUid);
            return;
        }

        var transferSystem = SEntMan.System<SolutionTransferSystem>();
        var sprayer = GetSolution(sprayerUid, "spray");
        var bottle = GetSolution(bottleUid, "drink");

        // So that only the one asked for refuses.
        if (refusal == Refusal.PourFromClosedBottle)
            SEntMan.RemoveComponent<SpraySafetyComponent>(sprayerUid);
        else
            SEntMan.RemoveComponent<Content.Shared.Nutrition.Components.OpenableComponent>(bottleUid);

        var moved = transferSystem.Transfer(new SolutionTransferData(userUid, bottleUid, bottle, sprayerUid, sprayer, FixedPoint2.New(5)));
        Assert.That(moved, Is.EqualTo(FixedPoint2.Zero));
    }

    private Entity<SolutionComponent> GetSolution(EntityUid uid, string name)
    {
        Assert.That(SEntMan.System<SharedSolutionContainerSystem>().TryGetSolution(uid, name, out var solution, out _));
        return solution!.Value;
    }
}
