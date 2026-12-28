using Jint.Native;
using Jint.Native.Object;

namespace Content.Server._KS14.Packet.Scripting;

/// <summary>
/// Bounds how many prototypes a value given to a built-in function can have, each being the prototype of the one before it.
/// </summary>
public static class PrototypeDepth
{
    private const int MaxPrototypes = 32;

    public static readonly string Message = $"An object can only have {MaxPrototypes} prototypes here";

    public static bool IsTooDeep(JsValue value)
    {
        var owner = value as ObjectInstance;
        for (var i = 0; owner != null; i++)
        {
            if (i > MaxPrototypes)
                return true;

            owner = owner.Prototype;
        }

        return false;
    }
}
