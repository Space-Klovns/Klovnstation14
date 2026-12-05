#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Client._KS14.Storage.ClosetDoor;
using Content.Client.Storage.Visualizers;
using Content.IntegrationTests.Fixtures;
using NUnit.Framework;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Storage;

/// <summary>
///     Checks every closet prototype's sprite against its visuals, without spawning any.
/// </summary>
/// <remarks>
///     Apart from <see cref="KsClosetDoorTest"/> because it needs a client that loads every RSI, which the engine skips
///         in tests unless asked, and asking costs a fresh pair.
/// </remarks>
[TestFixture]
public sealed class KsClosetStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, PreloadClientResources = true };

    /// <summary>
    ///     Every state an entity storage's visuals name is in its RSI. Closets whose door swings name no open door
    ///         state, and have the back of their door for the overlay to draw.
    /// </summary>
    [Test]
    public async Task TestEveryClosetStateExists()
    {
        await Client.WaitAssertion(() =>
        {
            var factory = CEntMan.ComponentFactory;
            var doorSystem = CEntMan.System<KsClosetDoorSystem>();
            var failures = new List<string>();
            var checkedSwinging = 0;

            foreach (var prototype in Client.ResolveDependency<IPrototypeManager>().EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract ||
                    !prototype.TryComp<EntityStorageVisualsComponent>(out var visualsComponent, factory) ||
                    !prototype.TryComp<SpriteComponent>(out var spriteComponent, factory) ||
                    spriteComponent.BaseRSI is not { } rsi)
                    continue;

                void CheckState(string? state, string field)
                {
                    if (state != null && !rsi.TryGetState(state, out _))
                        failures.Add($"{prototype.ID}: {field} '{state}' is not in {rsi.Path}");
                }

                CheckState(visualsComponent.StateBaseClosed, "stateBaseClosed");
                CheckState(visualsComponent.StateBaseOpen, "stateBaseOpen");
                CheckState(visualsComponent.StateDoorOpen, "stateDoorOpen");
                CheckState(visualsComponent.StateDoorClosed, "stateDoorClosed");

                if (!prototype.TryComp<KsClosetDoorVisualsComponent>(out var doorComponent, factory) ||
                    doorComponent.Duration <= TimeSpan.Zero)
                    continue;

                checkedSwinging++;
                foreach (var layerId in doorComponent.Layers.Keys)
                {
                    if (!doorSystem.TryGetMountedLayer((EntityUid.Invalid, spriteComponent), layerId, out _))
                        failures.Add($"{prototype.ID}: its door carries the layer '{layerId}', which its sprite doesn't have");
                }

                if (visualsComponent.StateDoorOpen != null)
                    failures.Add($"{prototype.ID}: its door swings, but it also has an open door state, which would be drawn over it");

                if (visualsComponent.StateDoorClosed == null)
                    failures.Add($"{prototype.ID}: its door swings, but it has no door state to swing");

                CheckState(visualsComponent.StateBaseClosed + KsClosetDoorVisualsComponent.BackStateSuffix, "the back of its door");
            }

            Assert.That(checkedSwinging, Is.GreaterThan(0), "no closet has a swinging door");
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        });
    }
}
