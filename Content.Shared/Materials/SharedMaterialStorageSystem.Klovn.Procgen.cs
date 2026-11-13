using Robust.Shared.Prototypes;

namespace Content.Shared.Materials;

public abstract partial class SharedMaterialStorageSystem
{
    /// <summary>Read raw local fuel storage without cloning dictionaries or raising material-provider events.</summary>
    public bool KsTryReadLocalMaterial(EntityUid uid, string materialId, out int amount)
    {
        amount = 0;
        if (!TryComp<MaterialStorageComponent>(uid, out var storage) || storage.Storage == null ||
            string.IsNullOrEmpty(materialId) || materialId.Length > 128) return false;
        amount = storage.Storage.GetValueOrDefault(new ProtoId<MaterialPrototype>(materialId));
        return amount >= 0;
    }
}
