using Robust.Client.Graphics;

namespace Content.Client._KS14.Graphics;

/// <summary>
///     Unique instances of one shader, handed out one per draw and all taken back at once.
/// </summary>
public sealed class KsShaderPool(ShaderPrototype shaderPrototype) : IDisposable
{
    private readonly List<ShaderInstance> _instances = [];
    private int _next;

    public ShaderInstance Next()
    {
        if (_next == _instances.Count)
            _instances.Add(shaderPrototype.InstanceUnique());

        return _instances[_next++];
    }

    public void Rewind()
    {
        _next = 0;
    }

    public void Dispose()
    {
        foreach (var instance in _instances)
            instance.Dispose();

        _instances.Clear();
        _next = 0;
    }
}
