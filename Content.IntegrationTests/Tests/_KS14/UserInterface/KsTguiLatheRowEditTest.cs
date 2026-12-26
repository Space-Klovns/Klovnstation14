#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.Windows.Lathe;
using Content.Client.Lathe;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Research.Prototypes;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     The lathe window reuses its rows by place in the list, so a row can be given another recipe, or be dropped, while the
///         player types an amount into it. That amount must never be queued for another recipe.
/// </summary>
[TestOf(typeof(KsTguiLatheRecipeRow))]
public sealed class KsTguiLatheRowEditTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: latheRecipe
  id: KsTestRowRecipeFirst
  result: Crowbar

- type: latheRecipe
  id: KsTestRowRecipeSecond
  result: Crowbar
";

    // Not static: these only exist in the test YAML above, and the linter validates static id fields.
    private readonly ProtoId<LatheRecipePrototype> _first = "KsTestRowRecipeFirst";
    private readonly ProtoId<LatheRecipePrototype> _second = "KsTestRowRecipeSecond";

    private readonly List<(string Recipe, int Amount)> _built = new();
    private DefaultWindow _window = default!;
    private KsTguiLatheRecipeRow _row = default!;
    private KsTguiInputButton _input = default!;

    /// <summary>
    ///     A row of the first recipe in an open window, with 3 typed into its amount.
    /// </summary>
    private void TypeIntoRow()
    {
        _built.Clear();
        _row = new KsTguiLatheRecipeRow(Client.System<LatheSystem>());
        _row.OnBuild += (recipe, amount) => _built.Add((recipe, amount));
        SetRecipe(_first);

        _window = new DefaultWindow();
        _window.Contents.AddChild(_row);
        _window.OpenCentered();

        _input = (KsTguiInputButton)_row.MaxButton;
        _input.BeginEdit();
        _input.SetEditText("3");
        Assert.That(_input.Editing, Is.True, "precondition: the amount is being typed");
    }

    private void SetRecipe(ProtoId<LatheRecipePrototype> recipe)
    {
        _row.SetRecipe(Client.ResolveDependency<IPrototypeManager>().Index(recipe), _ => [], canProduce: true, canProduceFive: true,
            canProduceTen: true, maxAmount: 10, () => new Control());
    }

    [Test]
    public async Task AnAmountIsNotQueuedForTheRecipeThatTookTheRow()
    {
        await Client.WaitPost(() =>
        {
            TypeIntoRow();
            SetRecipe(_second);
            _input.Finish(cancel: false);

            Assert.That(_built, Is.Empty, "The number was typed for the recipe that was there before.");
            _window.Close();
        });
    }

    [Test]
    public async Task AnAmountSurvivesAnUpdateOfItsOwnRecipe()
    {
        await Client.WaitPost(() =>
        {
            TypeIntoRow();
            SetRecipe(_first);
            _input.Finish(cancel: false);

            Assert.That(_built, Is.EqualTo(new[] { (_first.Id, 3) }), "A change of materials should not throw the number away.");
            _window.Close();
        });
    }

    [Test]
    public async Task DroppingTheRowDoesNotQueueAHalfTypedAmount()
    {
        await Client.WaitPost(() =>
        {
            TypeIntoRow();
            _window.Contents.RemoveChild(_row);

            Assert.That(_built, Is.Empty, "Losing the row is not pressing Enter.");
            _window.Close();
        });
    }
}
