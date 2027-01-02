using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Lidgren.Network;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     What an unmodified client looks like. Every value but <see cref="StackRoots"/> is pinned by <c>KsIntegrityExchangeTest</c> (a pooled client)
///         or <c>KsIntegrityProbeTest</c> (the engine's files on disk), which fail first when an engine bump changes one.
///         Run both after every RobustToolbox bump.
/// </summary>
internal static class KsIntegrityBaseline
{
    /// <summary>
    ///     What <c>IReflectionManager.Assemblies</c> returns: the engine's own list, the same object every time.
    /// </summary>
    public static readonly Type AssemblyListType = typeof(List<Assembly>);

    /// <summary>
    ///     What <c>IReflectionManager.FindAllTypes</c> returns: the engine's cache, boxed. Boxing makes a new
    ///         object each call, so only the type is comparable.
    /// </summary>
    public static readonly Type AllTypesResultType = typeof(ImmutableArray<Type>);

    /// <summary>
    ///     The array <c>Assembly.GetTypes</c> returns. The runtime hands out its own array of its own type
    ///         class, which content cannot name; anything that rebuilds the array makes a plain <c>Type[]</c>.
    /// </summary>
    public const string GetTypesArrayTypeName = "System.RuntimeType[]";

    /// <summary>
    ///     The stream the engine's on-disk user data provider opens.
    /// </summary>
    public const string UserDataStreamTypeName = "System.IO.FileStream";

    /// <summary>
    ///     What the runtime throws for a path whose directory is missing. Content cannot name the type.
    /// </summary>
    public const string DirectoryNotFoundTypeName = "System.IO.DirectoryNotFoundException";

    /// <summary>
    ///     One type from each engine and runtime assembly whose types an unmodified client registers somewhere a
    ///         probe looks. Their assemblies, with the mod loader's modules, are the trusted set. Assemblies are
    ///         compared by reference, never by name.
    /// </summary>
    public static readonly Type[] TrustedAssemblyAnchors =
    {
        typeof(object), // System.Private.CoreLib
        typeof(Enumerable), // System.Linq
        typeof(Stack<>), // System.Collections
        typeof(ImmutableArray), // System.Collections.Immutable
        typeof(Regex), // System.Text.RegularExpressions
        typeof(Uri), // System.Private.Uri
        typeof(EntitySystem), // Robust.Shared
        typeof(Angle), // Robust.Shared.Maths
        typeof(IClyde), // Robust.Client
        typeof(NetDeliveryMethod), // Lidgren.Network
    };

    /// <summary>
    ///     Base types whose every subclass the engine discovers by reflection. Anything a mod adds to the game is
    ///         one of these.
    /// </summary>
    public static readonly Type[] DiscoveredBaseTypes =
    {
        typeof(EntitySystem),
        typeof(IComponent),
        typeof(IConsoleCommand),
        typeof(Control),
        typeof(Overlay),
        typeof(UIController),
        typeof(IPrototype),
        typeof(GameShared),
    };

    /// <summary>
    ///     Types of known patching libraries, by assembly-qualified name. None ships with the engine or this
    ///         game, so none should resolve on an unmodified client. <c>ksIntegritySignature</c> prototypes add to
    ///         this list without a client update.
    /// </summary>
    public static readonly string[] PatcherTypeNames =
    {
        "HarmonyLib.Harmony, 0Harmony",
        "MonoMod.RuntimeDetour.Hook, MonoMod.RuntimeDetour",
        "MonoMod.Utils.DynamicMethodDefinition, MonoMod.Utils",
        "Sanabi.Framework.Game.Managers.AssemblyHidingManager, Sanabi.Framework",
    };

    /// <summary>
    ///     How the outermost frame of a stack captured on the game thread may start.
    /// </summary>
    /// <remarks>
    ///     Unverified: these are read from the engine's source, not recorded from a release client. The stack
    ///         root probe reports at <c>Info</c> until the manual run in the spec has confirmed them.
    /// </remarks>
    public static readonly string[] StackRoots =
    {
        "Robust.Client.Program.",
        "Robust.Client.GameController.",
        "Robust.Client.ContentStart.",
        "SS14.Loader.",
        "System.Threading.",
    };
}
