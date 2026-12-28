#nullable enable
using System.Linq;
using Content.Client._KS14.Shuttles.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Sensors;
using Content.Shared.Shuttles.BUIStates;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Sensors;

/// <summary>
///     The ESM roster lists emitters in the order they were numbered, past the point where the numbers get longer.
/// </summary>
[TestOf(typeof(KsEsmScreen))]
public sealed class KsEsmRosterOrderTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task ALongerNumberComesAfterAShorterOne()
    {
        string[] inOrder = ["E-101", "E-999", "E-1000"];

        await Client.WaitAssertion(() =>
        {
            var state = new NavInterfaceState(100f, null, null, [])
            {
                KsSensorNav = new KsSensorNavState
                {
                    HasElint = true,
                    Contacts = inOrder.Reverse().Select(Contact).ToList(),
                },
            };

            var screen = new KsEsmScreen();
            screen.UpdateState(state);

            var rows = screen.FindControl<BoxContainer>("RosterList").Children.OfType<Button>().Select(row => row.Text!);
            Assert.That(rows.Select(text => inOrder.LastOrDefault(text.Contains)), Is.EqualTo(inOrder));
            screen.Dispose();
        });
    }

    private static KsSensorContactState Contact(string designation, int index)
    {
        return new KsSensorContactState
        {
            Grid = new NetEntity(100000 + index),
            Designation = designation,
            Quality = KsPositionQuality.Bearing,
        };
    }
}
