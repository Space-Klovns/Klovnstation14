using System.Linq;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Bounded declaration metadata for group authoring, not native placement capability.</summary>
internal static class KsProcgenThemeAssemblyCatalog
{
    internal static KsProcgenThemeAssemblyChoice[] Capture(IPrototypeManager manager, int maximum, out bool truncated)
    {
        truncated = false;
        var choices = new List<KsProcgenThemeAssemblyChoice>();
        foreach (var assembly in manager.EnumeratePrototypes<KsProcgenAssemblyPrototype>().OrderBy(item => item.ID, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(assembly.ID) || assembly.ID.Length > 256 || assembly.ID.Any(char.IsControl) || assembly.Members == null || assembly.Members.Count is < 1 or > 64 || assembly.Variants == null ||
                assembly.Variants.Count > 16 || assembly.Variants.Any(variant => variant == null || variant.Members == null || variant.Members.Count is < 1 or > 64))
            { truncated = true; continue; }
            var members = assembly.Members.Concat(assembly.Variants.SelectMany(variant => variant.Members)).ToArray();
            if (members.Any(member => member == null)) { truncated = true; continue; }
            var bindings = members.Select(member => member.Binding).OfType<string>().Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (bindings.Length > KsProcgenThemeFurnishingValues.MaximumBindings ||
                bindings.Any(binding => string.IsNullOrWhiteSpace(binding) || binding.Length > 128 || binding.Any(char.IsControl)))
            { truncated = true; continue; }
            if (choices.Count >= maximum) { truncated = true; break; }
            choices.Add(new(assembly.ID, bindings, assembly.Members.Count, assembly.Variants.Count + 1));
        }
        return choices.ToArray();
    }
}
