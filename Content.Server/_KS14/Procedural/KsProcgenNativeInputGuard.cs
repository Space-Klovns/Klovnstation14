using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.TypeSerializers.Interfaces;

namespace Content.Server._KS14.Procedural;

internal interface IKsProcgenNativeInputGuardContext
{
    KsProcgenNativeInputGuard? InputGuard { get; set; }
}

/// <summary>
/// Guards values handed to public native collection writers, including values from engine-private
/// fields. The normal native codecs and all nested prototype/resource observers remain in use.
/// </summary>
internal sealed class KsProcgenNativeInputGuard(Action<long, int> reserve, Action<object, int>? inspect = null)
{
    private readonly HashSet<object> _active = new(ReferenceEqualityComparer.Instance);

    public IDisposable Enter(object value, int count, int width = 1)
    {
        if (_active.Contains(value))
            throw new KsProcgenCapturedPrototypeException("CapturedPrototypeObjectCycle");
        reserve((long) count * width, _active.Count);
        _active.Add(value);
        try { inspect?.Invoke(value, _active.Count - 1); }
        catch
        {
            _active.Remove(value);
            throw;
        }
        return new ExitScope(this, value);
    }

    private sealed class ExitScope(KsProcgenNativeInputGuard owner, object value) : IDisposable
    {
        private bool _disposed;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner._active.Remove(value);
        }
    }

    internal static void RegisterArray(SerializationManager.SerializerProvider provider, Type type)
    {
        if (!type.IsSZArray)
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedArrayRank");
        if (provider.TryGetTypeSerializer(typeof(ITypeWriter<>), type, out var existing))
        {
            if (existing is IKsProcgenGuardedArrayWriter) return;
            throw new KsProcgenCapturedPrototypeException("UnsupportedCapturedArrayCodec");
        }
        provider.RegisterSerializer(typeof(KsProcgenGuardedArrayWriter<>).MakeGenericType(type.GetElementType()!));
    }

    internal static void Register(SerializationManager.SerializerProvider provider)
    {
        provider.RegisterSerializer(typeof(KsProcgenGuardedDictionaryWriter<,>));
        provider.RegisterSerializer(typeof(KsProcgenGuardedListWriter<>));
        provider.RegisterSerializer(typeof(KsProcgenGuardedSetWriter<>));
    }
}
