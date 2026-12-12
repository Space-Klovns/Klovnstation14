using System.Linq;
using System.Numerics;
using Content.Client.Message;
using Content.Shared._KS14.Chemistry;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.MedicalScanner;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.HealthAnalyzer.UI;

// The chemicals in the patient's blood and stomach, in a column to the right of the stock readout.
public sealed partial class HealthAnalyzerControl
{
    /// <summary>
    ///     Lists the reagents in the blood and in the stomach in the column to the right, hiding a list with nothing in it.
    /// </summary>
    private void KsDrawChemicals(HealthAnalyzerUiState state)
    {
        KsHideChemicals();

        var hasBlood = state.KsBloodReagents is { Count: > 0 };
        var hasStomach = state.KsStomachReagents is { Count: > 0 };
        if (!hasBlood && !hasStomach)
            return;

        KsChemicalsDivider.Visible = true;
        KsChemicalsContainer.Visible = true;
        KsChemicalsContainer.AddChild(new Label { Text = Loc.GetString("ks-health-analyzer-chemicals") });

        // Overdoses are of what is in the blood; the stomach only holds what is still on its way there.
        if (hasBlood)
            KsDrawChemicalList("ks-health-analyzer-chemicals-bloodstream", state.KsBloodReagents!, KsReagentOverdose.IsOverdosing);

        if (hasStomach)
            KsDrawChemicalList("ks-health-analyzer-chemicals-stomach", state.KsStomachReagents!, isOverdosing: null);
    }

    private void KsHideChemicals()
    {
        KsChemicalsContainer.RemoveAllChildren();
        KsChemicalsDivider.Visible = false;
        KsChemicalsContainer.Visible = false;
    }

    private void KsDrawChemicalList(LocId title, List<ReagentQuantity> reagents, Func<ReagentPrototype, FixedPoint2, bool>? isOverdosing)
    {
        KsChemicalsContainer.AddChild(new Label
        {
            Text = Loc.GetString(title),
            StyleClasses = { "KsTguiLabelKey" },
            Margin = new Thickness(0, 4, 0, 0),
        });

        var grid = new GridContainer { Columns = 3 };
        foreach (var quantity in reagents.OrderByDescending(reagent => reagent.Quantity))
        {
            _prototypes.TryIndex<ReagentPrototype>(quantity.Reagent.Prototype, out var reagent);

            // The reagent's own colour in place of a bullet.
            var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal };
            row.AddChild(new PanelContainer
            {
                SetSize = new Vector2(10, 10),
                Margin = new Thickness(4, 0, 6, 0),
                VerticalAlignment = VAlignment.Center,
                PanelOverride = new StyleBoxFlat { BackgroundColor = reagent?.SubstanceColor ?? Color.White },
            });
            row.AddChild(CreateDiagnosticItemLabel(reagent?.LocalizedName ?? quantity.Reagent.Prototype.ToString()));
            grid.AddChild(row);

            grid.AddChild(new Label
            {
                Text = Loc.GetString("ks-health-analyzer-chemical-amount", ("amount", (float) quantity.Quantity)),
                Margin = new Thickness(8, 0, 0, 0),
            });

            var overdose = new RichTextLabel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VAlignment.Center };
            if (isOverdosing != null && reagent != null && isOverdosing(reagent, quantity.Quantity))
                overdose.SetMarkup(Loc.GetString("ks-health-analyzer-chemical-overdosing"));
            grid.AddChild(overdose);
        }

        KsChemicalsContainer.AddChild(grid);
    }
}
