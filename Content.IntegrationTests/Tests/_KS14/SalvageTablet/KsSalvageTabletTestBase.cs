#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.SalvageTablet;
using Content.Shared._KS14.SalvageTablet;
using Content.Shared.Hands.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SalvageTablet;

/// <summary>
///     The scene every salvage tablet fixture starts from: a human holding a tablet in one hand and an ID in the other.
///         The human, the salvage ID and the tablet's own parent stay live prototypes, as they are the subject (the
///         salvager's body, the access the tablet checks, the tablet itself), not tuning.
/// </summary>
public abstract class KsSalvageTabletTestBase : GameTest
{
    protected static readonly EntProtoId Human = "MobHuman";
    protected static readonly EntProtoId SalvageId = "SalvageIDCard";

    protected sealed class Scene
    {
        public EntityUid UserUid;
        public EntityUid TabletUid;
        public EntityUid CardUid;
        public EntityCoordinates Coordinates;
    }

    /// <param name="loggedIn">Whether the tablet is logged in to the card before the scene is handed over.</param>
    protected async Task<Scene> SetUpSceneAsync(EntProtoId card, EntProtoId tablet, bool loggedIn = false)
    {
        var testMap = await Pair.CreateTestMap();
        var scene = new Scene { Coordinates = new EntityCoordinates(testMap.Grid, 0.5f, 0.5f) };
        await Server.WaitAssertion(() =>
        {
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            scene.UserUid = SEntMan.SpawnEntity(Human, scene.Coordinates);
            scene.CardUid = SEntMan.SpawnEntity(card, scene.Coordinates);
            scene.TabletUid = SEntMan.SpawnEntity(tablet, scene.Coordinates);
            // The tablet first, so it is in the active hand, as it has to be to open or to scan.
            Assert.That(handsSystem.TryPickupAnyHand(scene.UserUid, scene.TabletUid), Is.True);
            Assert.That(handsSystem.TryPickupAnyHand(scene.UserUid, scene.CardUid), Is.True);
            if (loggedIn)
                Assert.That(SEntMan.System<KsSalvageTabletSystem>().TryLogin(Tablet(scene), scene.UserUid), Is.True);
        });
        await Pair.RunTicksSync(5);
        return scene;
    }

    protected Entity<KsSalvageTabletComponent> Tablet(Scene scene) => (scene.TabletUid, SEntMan.GetComponent<KsSalvageTabletComponent>(scene.TabletUid));

    protected Entity<KsMinerAccountComponent> Account(Scene scene) => (scene.CardUid, SEntMan.GetComponent<KsMinerAccountComponent>(scene.CardUid));
}
