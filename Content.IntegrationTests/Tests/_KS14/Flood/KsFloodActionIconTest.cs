#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Flood;

public sealed class KsFloodActionIconTest : GameTest
{
    /// <summary>
    /// Two different Flood actions with one icon cannot be told apart without hovering over them.
    /// </summary>
    [Test]
    public async Task DifferentActionsHaveDifferentIcons()
    {
        await Server.WaitAssertion(() =>
        {
            var actions = SProtoMan.EnumeratePrototypes<EntityPrototype>()
                .Where(prototype => !prototype.Abstract && prototype.ID.StartsWith("KsFloodAction"))
                .Select(prototype => (prototype.Name, Icon: prototype.TryComp<ActionComponent>(out var component, SEntMan.ComponentFactory)
                    ? component.Icon switch
                    {
                        SpriteSpecifier.Rsi rsi => $"{rsi.RsiPath}:{rsi.RsiState}",
                        SpriteSpecifier.Texture texture => texture.TexturePath.ToString(),
                        _ => null,
                    }
                    : null))
                .ToList();
            Assert.That(actions.Select(action => action.Name).Distinct().Count(), Is.GreaterThan(1),
                "No two different Flood actions were found to compare.");
            Assert.That(actions.Select(action => action.Icon), Has.None.Null, "An action has no icon to compare.");

            var shared = actions
                .GroupBy(action => action.Icon)
                .Where(group => group.Select(action => action.Name).Distinct().Count() > 1)
                .Select(group => $"{group.Key}: {string.Join(", ", group.Select(action => action.Name))}")
                .ToList();

            Assert.That(shared, Is.Empty);
        });
    }
}
