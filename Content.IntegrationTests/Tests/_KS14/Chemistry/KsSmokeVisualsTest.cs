#nullable enable
using Content.Client.Chemistry.Visualizers;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Smoking;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
/// How a smoke's reagent colour, <c>ksColor</c> and <c>ksAlpha</c> combine into its sprite's colour.
/// </summary>
[TestOf(typeof(SmokeVisualizerSystem))]
public sealed class KsSmokeVisualsTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsSmokeVisualsTestPlain
  components:
  - type: Sprite
    sprite: Effects/chemsmoke.rsi
    state: chemsmoke
  - type: Appearance
  - type: SmokeVisuals

- type: entity
  parent: KsSmokeVisualsTestPlain
  id: KsSmokeVisualsTestAlpha
  components:
  - type: SmokeVisuals
    ksAlpha: 0.2

- type: entity
  parent: KsSmokeVisualsTestPlain
  id: KsSmokeVisualsTestColor
  components:
  - type: SmokeVisuals
    ksColor: '#00FF0066'

- type: entity
  parent: KsSmokeVisualsTestPlain
  id: KsSmokeVisualsTestBoth
  components:
  - type: SmokeVisuals
    ksColor: '#00FF0066'
    ksAlpha: 0.5
";

    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task OverridesCombine()
    {
        var map = await Pair.CreateTestMap();
        var reagentColor = new Color(1f, 0f, 0f, 0.8f);
        var overrideColor = Color.FromHex("#00FF0066");
        (string Prototype, Color Expected)[] cases =
        [
            ("KsSmokeVisualsTestPlain", reagentColor),
            ("KsSmokeVisualsTestAlpha", reagentColor.WithAlpha(0.2f)),
            ("KsSmokeVisualsTestColor", overrideColor),
            ("KsSmokeVisualsTestBoth", overrideColor.WithAlpha(overrideColor.A * 0.5f)),
        ];

        var uids = new EntityUid[cases.Length];
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < cases.Length; i++)
            {
                uids[i] = SSpawnAtPosition(cases[i].Prototype, map.GridCoords);
                SEntMan.System<SharedAppearanceSystem>().SetData(uids[i], SmokeVisuals.Color, reagentColor);
            }
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                for (var i = 0; i < cases.Length; i++)
                {
                    var sprite = CEntMan.GetComponent<SpriteComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(uids[i])));
                    Assert.That(sprite.Color, Is.EqualTo(cases[i].Expected), cases[i].Prototype);
                }
            }
        });
    }
}
