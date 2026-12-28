using Content.Shared._KS14.Fluidmos.Mixing;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Fluidmos;

/// <content>
///     How reagents' liquids mix: the Margules coefficients and which pairs don't mix at all.
/// </content>
public sealed partial class KsFluidmosPropertiesSystem
{
    /// <summary>
    ///     Margules <c>A</c> at 298 K between each pair of mixing families, by family index, symmetric.
    /// </summary>
    private float[,] _familyInteractions = new float[0, 0];

    /// <summary>
    ///     Whether each pair of mixing families is immiscible, by family index, symmetric.
    /// </summary>
    private bool[,] _familyImmiscible = new bool[0, 0];

    /// <summary>
    ///     Margules <c>A</c> at 298 K for named pairs of reagents, under both orders.
    /// </summary>
    private Dictionary<(ProtoId<ReagentPrototype>, ProtoId<ReagentPrototype>), float> _pairInteractions = new();

    /// <summary>
    ///     Every reagent named in a pair interaction.
    /// </summary>
    private HashSet<ProtoId<ReagentPrototype>> _pairedReagents = new();

    /// <summary>
    ///     The Margules <c>A</c> at 298 K between two reagents: their named pair's, else their families', else zero.
    /// </summary>
    public float Interaction(KsFluidReagentProperties first, KsFluidReagentProperties second)
    {
        if (first.InNamedPair && second.InNamedPair && _pairInteractions.TryGetValue((first.Id, second.Id), out var margules))
            return margules;

        if (first.MixingFamily < 0 || second.MixingFamily < 0)
            return 0f;

        return _familyInteractions[first.MixingFamily, second.MixingFamily];
    }

    /// <summary>
    ///     Whether two reagents' liquids form separate phases.
    /// </summary>
    public bool Immiscible(KsFluidReagentProperties first, KsFluidReagentProperties second)
    {
        return first.MixingFamily >= 0 && second.MixingFamily >= 0 && _familyImmiscible[first.MixingFamily, second.MixingFamily];
    }

    /// <summary>
    ///     Rebuilds the family and pair tables, returning each family's index.
    /// </summary>
    private Dictionary<string, int> RebuildMixing()
    {
        var familyIndices = new Dictionary<string, int>();
        var families = new List<KsFluidMixingFamilyPrototype>();
        foreach (var family in ProtoMan.EnumeratePrototypes<KsFluidMixingFamilyPrototype>())
        {
            familyIndices[family.ID] = families.Count;
            families.Add(family);
        }

        var interactions = new float[families.Count, families.Count];
        var immiscible = new bool[families.Count, families.Count];
        for (var i = 0; i < families.Count; i++)
        {
            foreach (var (other, margules) in families[i].Interactions)
            {
                if (!familyIndices.TryGetValue(other, out var j))
                    continue;

                interactions[i, j] = margules;
                interactions[j, i] = margules;
            }

            foreach (var other in families[i].ImmiscibleWith)
            {
                if (!familyIndices.TryGetValue(other, out var j))
                    continue;

                immiscible[i, j] = true;
                immiscible[j, i] = true;
            }
        }

        var pairs = new Dictionary<(ProtoId<ReagentPrototype>, ProtoId<ReagentPrototype>), float>();
        var pairedReagents = new HashSet<ProtoId<ReagentPrototype>>();
        foreach (var pair in ProtoMan.EnumeratePrototypes<KsFluidPairInteractionPrototype>())
        {
            pairs[(pair.First, pair.Second)] = pair.Margules;
            pairs[(pair.Second, pair.First)] = pair.Margules;
            pairedReagents.Add(pair.First);
            pairedReagents.Add(pair.Second);
        }

        _familyInteractions = interactions;
        _familyImmiscible = immiscible;
        _pairInteractions = pairs;
        _pairedReagents = pairedReagents;
        return familyIndices;
    }
}
