#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Accessories;
using Content.Client.Inventory;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Accessories;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using ServerTransformSystem = Robust.Server.GameObjects.TransformSystem;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Accessories;

/// <summary>
///     <see cref="KsAccessoryVisualsSystem"/>: an attached accessory is a layer on the wearer, over the jumpsuit.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAccessoryVisualsSystem))]
public sealed class KsAccessoryVisualsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string Slot = "jumpsuit";
    private const string ArmbandRsi = "_KS14/Clothing/Accessories/armbands.rsi";

    private readonly EntProtoId _mob = "MobHuman";
    private readonly EntProtoId _uniform = "ClothingUniformJumpsuitColorGrey";
    private readonly EntProtoId _twoArmbandUniform = "KsAccessoryVisualsTestTwoArmbandUniform";
    private readonly EntProtoId _accessory = "KsAccessoryVisualsTestArmband";
    private static readonly EntProtoId ChameleonUniform = "ClothingUniformJumpsuitChameleon";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: ClothingUniformJumpsuitColorGrey
  id: KsAccessoryVisualsTestTwoArmbandUniform
  components:
  - type: KsAccessoryHolder
    slots:
      Armband: 2
    maxAccessories: 3

- type: entity
  id: KsAccessoryVisualsTestArmband
  components:
  - type: Item
  - type: Sprite
    sprite: _KS14/Clothing/Accessories/armbands.rsi
    state: red
  - type: KsAccessory
    category: Armband
    wornVisuals:
      '':
      - state: red-accessory
";

    [Test]
    public async Task AccessoryIsALayerOverTheUniformAndFollowsItAway()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid mob = default, uniform = default, accessory = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnEntity(_mob, coordinates);
            uniform = SEntMan.SpawnEntity(_uniform, coordinates);
            accessory = SEntMan.SpawnEntity(_accessory, coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(mob, uniform, Slot, silent: true, force: true));
        });
        await Pair.RunTicksSync(5);

        var key = "";
        await Server.WaitPost(() => key = $"ks-accessory-{Slot}-{SEntMan.GetNetEntity(accessory)}-0");
        var clientMob = Pair.ToClientUid(mob);

        void AssertLayer(bool present, string message)
        {
            var sprite = CEntMan.GetComponent<SpriteComponent>(clientMob);
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var found = spriteSystem.LayerMapTryGet((clientMob, sprite), key, out var index, false);
            Assert.That(found, Is.EqualTo(present), message);
            if (!present)
                return;

            var layer = (SpriteComponent.Layer)sprite[index];
            Assert.That(layer.RSI?.Path.ToString(), Does.EndWith(ArmbandRsi), "the accessory's RSI, not the uniform's");

            // Directly over the uniform: only the uniform's own layers (and their displacement layers) between.
            var slots = CEntMan.GetComponent<InventorySlotsComponent>(clientMob);
            var uniformKeys = slots.VisualLayerKeys[Slot];
            Assert.That(spriteSystem.LayerMapTryGet((clientMob, sprite), $"{Slot}-0", out var uniformIndex, false), "uniform layer");
            Assert.That(index, Is.GreaterThan(uniformIndex));
            for (var between = uniformIndex + 1; between < index; between++)
            {
                var betweenKey = "";
                foreach (var candidate in uniformKeys)
                {
                    if (spriteSystem.LayerMapTryGet((clientMob, sprite), candidate, out var candidateIndex, false) && candidateIndex == between)
                        betweenKey = candidate;
                }

                Assert.That(betweenKey, Is.Not.Empty, "only the uniform's layers sit between");
            }
        }

        await Client.WaitAssertion(() => AssertLayer(false, "nothing before attaching"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(true, "after attaching"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsAccessorySystem>().TryDetach(mob, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(false, "after detaching"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(mob, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(true, "attached again"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<InventorySystem>().TryUnequip(mob, Slot, force: true)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertLayer(false, "after the uniform came off"));
    }

    [Test]
    public async Task EachFurtherAccessoryOnTheIconMovesByTheStep()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid uniform = default, first = default, second = default;
        await Server.WaitPost(() =>
        {
            uniform = SEntMan.SpawnEntity(_twoArmbandUniform, coordinates);
            first = SEntMan.SpawnEntity(_accessory, coordinates);
            second = SEntMan.SpawnEntity(_accessory, coordinates);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(null, uniform, first));
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(null, uniform, second));
        });
        await Pair.RunTicksSync(5);

        var accessoryNets = new[] { SEntMan.GetNetEntity(first), SEntMan.GetNetEntity(second) };
        await Client.WaitAssertion(() =>
        {
            var clientUniform = Pair.ToClientUid(uniform);
            var sprite = CEntMan.GetComponent<SpriteComponent>(clientUniform);
            var holder = CEntMan.GetComponent<KsAccessoryHolderComponent>(clientUniform);
            var offsets = new List<Vector2>();
            foreach (var accessoryNet in accessoryNets)
            {
                var key = $"ks-accessory-icon-{accessoryNet}";
                Assert.That(CEntMan.System<SpriteSystem>().LayerMapTryGet((clientUniform, sprite), key, out var index, false));
                offsets.Add(((SpriteComponent.Layer)sprite[index]).Offset);
            }

            Assert.That(offsets.Select(offset => offset.Y).OrderBy(y => y).Last() - offsets.Select(offset => offset.Y).OrderBy(y => y).First(),
                Is.EqualTo(holder.IconOffsetStep.Y).Within(0.0001f), "the second armband is one step above the first");
            Assert.That(offsets, Does.Contain(holder.IconOffset));
            Assert.That(offsets, Does.Contain(holder.IconOffset + holder.IconOffsetStep));
        });
    }

    [Test]
    public async Task AccessoryIsShownOnTheUniformsOwnIcon()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid uniform = default, accessory = default;
        var key = "";
        await Server.WaitPost(() =>
        {
            uniform = SEntMan.SpawnEntity(_uniform, coordinates);
            accessory = SEntMan.SpawnEntity(_accessory, coordinates);
            key = $"ks-accessory-icon-{SEntMan.GetNetEntity(accessory)}";
        });
        await Pair.RunTicksSync(5);
        var clientUniform = Pair.ToClientUid(uniform);

        void AssertIcon(bool present, string message)
        {
            var sprite = CEntMan.GetComponent<SpriteComponent>(clientUniform);
            var found = CEntMan.System<SpriteSystem>().LayerMapTryGet((clientUniform, sprite), key, out var index, false);
            Assert.That(found, Is.EqualTo(present), message);
            if (!present)
                return;

            var layer = (SpriteComponent.Layer)sprite[index];
            Assert.That(layer.RSI?.Path.ToString(), Does.EndWith(ArmbandRsi));
            Assert.That(layer.Scale.X, Is.LessThan(1f), "drawn small");

            var holder = CEntMan.GetComponent<KsAccessoryHolderComponent>(clientUniform);
            Assert.That(layer.Offset, Is.EqualTo(holder.IconOffset), "the first accessory sits at the icon offset");
        }

        await Client.WaitAssertion(() => AssertIcon(false, "nothing before attaching"));

        // Not worn: the icon is on the uniform however it is carried.
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(null, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertIcon(true, "after attaching"));

        await Server.WaitAssertion(() => Assert.That(SEntMan.System<KsAccessorySystem>().TryDetach(null, uniform, accessory)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertIcon(false, "after detaching"));
    }

    /// <summary>
    ///     A jumpsuit that comes into view already carrying its accessories (spawned and attached out of PVS range)
    ///         draws them, on its own icon and on its wearer.
    /// </summary>
    [Test]
    public async Task AccessoriesAttachedOutOfViewAreDrawnWhenTheyComeIntoView()
    {
        await OverrideCVar(Side.Server, CVars.NetPVS, true);
        var testMap = await Pair.CreateTestMap();
        var far = new MapCoordinates(500f, 0.5f, testMap.MapId);
        var near = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid viewer = default, uniform = default, wornUniform = default, mob = default;
        EntityUid accessory = default, wornAccessory = default;
        await Server.WaitPost(() =>
        {
            viewer = SEntMan.SpawnEntity(null, near);
            SEntMan.EnsureComponent<EyeComponent>(viewer);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, viewer);

            uniform = SEntMan.SpawnEntity(_uniform, far);
            accessory = SEntMan.SpawnEntity(_accessory, far);
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(null, uniform, accessory));

            mob = SEntMan.SpawnEntity(_mob, far);
            wornUniform = SEntMan.SpawnEntity(_uniform, far);
            wornAccessory = SEntMan.SpawnEntity(_accessory, far);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(mob, wornUniform, Slot, silent: true, force: true));
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(null, wornUniform, wornAccessory));
        });
        await Pair.RunTicksSync(30);

        var uniformNet = SEntMan.GetNetEntity(uniform);
        var mobNet = SEntMan.GetNetEntity(mob);
        var accessoryNet = SEntMan.GetNetEntity(accessory);
        var wornAccessoryNet = SEntMan.GetNetEntity(wornAccessory);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.TryGetEntity(uniformNet, out var known) && (CEntMan.GetComponent<MetaDataComponent>(known.Value).Flags & MetaDataFlags.Detached) == 0,
                Is.False, "control: out of range, so the client has not been sent it"));

        await Server.WaitPost(() =>
        {
            var transformSystem = SEntMan.System<ServerTransformSystem>();
            transformSystem.SetMapCoordinates(uniform, near);
            transformSystem.SetMapCoordinates(mob, near);
        });
        await Pair.RunTicksSync(30);

        await Client.WaitAssertion(() =>
        {
            var spriteSystem = CEntMan.System<SpriteSystem>();
            var iconKey = $"ks-accessory-icon-{accessoryNet}";
            var clientUniform = Pair.ToClientUid(uniform);
            Assert.That(spriteSystem.LayerMapTryGet((clientUniform, CEntMan.GetComponent<SpriteComponent>(clientUniform)), iconKey, out _, false),
                "icon layer on the uniform that came into view");

            var clientMob = CEntMan.GetEntity(mobNet);
            var wornKey = $"ks-accessory-{Slot}-{wornAccessoryNet}-0";
            Assert.That(spriteSystem.LayerMapTryGet((clientMob, CEntMan.GetComponent<SpriteComponent>(clientMob)), wornKey, out _, false),
                "worn layer on the wearer that came into view");
        });
    }

    /// <summary>
    ///     A chameleon jumpsuit copies its disguise's whole sprite over its own, which drops the layers that
    ///     show its accessories on the icon.
    /// </summary>
    [Test]
    public async Task ChameleonJumpsuitKeepsItsAccessoryIconsWhenTheDisguiseChanges()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(0.5f, 0.5f, testMap.MapId);
        EntityUid uniform = default, accessory = default;
        string key = "";
        await Server.WaitPost(() =>
        {
            uniform = SEntMan.SpawnEntity(ChameleonUniform, coordinates);
            accessory = SEntMan.SpawnEntity(_accessory, coordinates);
            key = $"ks-accessory-icon-{SEntMan.GetNetEntity(accessory)}";
            Assert.That(SEntMan.System<KsAccessorySystem>().TryAttach(null, uniform, accessory));
        });
        await Pair.RunTicksSync(5);

        void AssertIcon(string when)
        {
            var clientUniform = Pair.ToClientUid(uniform);
            Assert.That(CEntMan.System<SpriteSystem>().LayerMapTryGet((clientUniform, CEntMan.GetComponent<SpriteComponent>(clientUniform)), key, out _, false),
                $"icon layer {when}");
        }

        await Client.WaitAssertion(() => AssertIcon("before changing the disguise"));

        await Server.WaitAssertion(() =>
        {
            var chameleon = SEntMan.System<SharedChameleonClothingSystem>();
            var component = SEntMan.GetComponent<ChameleonClothingComponent>(uniform);
            var other = chameleon.GetValidTargets(SlotFlags.INNERCLOTHING).First(proto => proto != component.Default);
            chameleon.SetSelectedPrototype(uniform, other, forceUpdate: true);
        });
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => AssertIcon("after changing the disguise"));
    }
}
