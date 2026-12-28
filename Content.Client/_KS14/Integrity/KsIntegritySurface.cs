using System.Diagnostics;
using System.IO;
using System.Reflection;
using Content.Client.UserInterface.Systems.Bwoink;
using Content.Shared._KS14.Integrity;
using Robust.Client.Console;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Console;
using Robust.Shared.ContentPack;
using Robust.Shared.Reflection;
using Robust.Shared.Utility;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     An engine registry whose entries' types the probes check.
/// </summary>
internal enum KsIntegrityRegistry : byte
{
    EntitySystems,
    Components,
    ConsoleCommands,
    Overlays,
    Dependencies,
}

/// <summary>
///     A content method that starts by counting its own call, so that a probe can tell whether it still runs.
/// </summary>
internal enum KsIntegrityCanary : byte
{
    /// <summary>
    ///     <see cref="AHelpUIController"/>'s handler for an incoming admin help message.
    /// </summary>
    ReceivedBwoink = 0,
}

/// <summary>
///     Every engine and runtime call the integrity probes make, and nothing else. Probes call this, never the
///         engine, so that tests can substitute a client that answers the way a patched one does: a test cannot
///         install hooks into the process it shares with every other test.
/// </summary>
/// <remarks>
///     It is one more place a patch could target, which changes nothing: the calls behind it are patchable
///         already.
/// </remarks>
internal interface IKsIntegritySurface
{
    /// <summary>
    ///     <see cref="IReflectionManager.Assemblies"/>, as the object the engine returned.
    /// </summary>
    object GetAssemblyList();

    /// <summary>
    ///     <see cref="IReflectionManager.FindAllTypes"/>, as the object the engine returned.
    /// </summary>
    IEnumerable<Type> FindAllTypes();

    /// <summary>
    ///     <see cref="IReflectionManager.GetAllChildren(Type, bool)"/>, exclusive of the base type.
    /// </summary>
    IEnumerable<Type> GetAllChildren(Type baseType);

    /// <summary>
    ///     <see cref="IModLoader.LoadedModules"/>.
    /// </summary>
    IEnumerable<Assembly> GetLoadedModules();

    /// <summary>
    ///     <see cref="Type.Assembly"/>.
    /// </summary>
    Assembly GetAssembly(Type type);

    /// <summary>
    ///     <see cref="Type.BaseType"/>. The timing probe's control: a getter as cheap as
    ///         <see cref="GetAssembly"/> that nothing has a reason to hook.
    /// </summary>
    Type? GetBaseType(Type type);

    /// <summary>
    ///     <see cref="Assembly.GetTypes"/>.
    /// </summary>
    Type[] GetTypes(Assembly assembly);

    /// <summary>
    ///     <see cref="Type.GetType(string)"/>.
    /// </summary>
    Type? ResolveType(string assemblyQualifiedName);

    /// <summary>
    ///     The types of everything in <paramref name="registry"/>.
    /// </summary>
    IEnumerable<Type> GetRegistryTypes(KsIntegrityRegistry registry);

    /// <summary>
    ///     <see cref="IUserInterfaceManager.AllRoots"/>.
    /// </summary>
    IEnumerable<Control> GetUiRoots();

    /// <summary>
    ///     <see cref="Environment.StackTrace"/>.
    /// </summary>
    string GetStackTrace();

    /// <summary>
    ///     <see cref="Exception.StackTrace"/>.
    /// </summary>
    string? GetStackTrace(Exception exception);

    /// <summary>
    ///     The declaring type of <see cref="Exception.TargetSite"/>.
    /// </summary>
    /// <param name="hasSite">False if the exception records no throwing method at all.</param>
    Type? GetThrowSiteType(Exception exception, out bool hasSite);

    /// <summary>
    ///     <see cref="Exception.Source"/>.
    /// </summary>
    string? GetSource(Exception exception);

    /// <summary>
    ///     <see cref="Stopwatch.GetTimestamp"/>: wall-clock, unlike game time, which pauses and scales.
    /// </summary>
    long GetTimestamp();

    /// <summary>
    ///     <see cref="Stopwatch.Frequency"/>.
    /// </summary>
    long TimestampFrequency { get; }

    /// <summary>
    ///     Whether user data is the engine's on-disk provider. The user data probes compare against what that
    ///         provider does; the in-memory provider of an integration test or a replay behaves differently, and
    ///         honestly so.
    /// </summary>
    bool UserDataIsDiskBacked { get; }

    bool UserDataExists(ResPath path);

    void UserDataCreateDirectory(ResPath path);

    void UserDataDelete(ResPath path);

    Stream UserDataOpen(ResPath path, FileMode fileMode, FileAccess access, FileShare share);

    /// <summary>
    ///     Sends <paramref name="text"/> to the server as a console command, as a player typing it would.
    /// </summary>
    void SendServerCommand(string text);

    /// <summary>
    ///     Calls <paramref name="canary"/>'s method in the way that makes it return right after counting the call.
    /// </summary>
    /// <returns>False if the method could not be reached, so nothing can be concluded.</returns>
    bool TryCallCanary(KsIntegrityCanary canary);
}

/// <summary>
///     The real client: every call forwards to the engine or the runtime.
/// </summary>
internal sealed partial class KsIntegritySurface : IKsIntegritySurface
{
    internal const string DiskProviderTypeName = "Robust.Shared.ContentPack.WritableDirProvider";

    [Dependency] private IReflectionManager _reflectionManager = default!;
    [Dependency] private IModLoader _modLoader = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IEntitySystemManager _entitySystemManager = default!;
    [Dependency] private IComponentFactory _componentFactory = default!;
    [Dependency] private IClientConsoleHost _consoleHost = default!;
    [Dependency] private IOverlayManager _overlayManager = default!;
    [Dependency] private IDependencyCollection _dependencyCollection = default!;
    [Dependency] private IUserInterfaceManager _userInterfaceManager = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    public object GetAssemblyList()
    {
        return _reflectionManager.Assemblies;
    }

    public IEnumerable<Type> FindAllTypes()
    {
        return _reflectionManager.FindAllTypes();
    }

    public IEnumerable<Type> GetAllChildren(Type baseType)
    {
        return _reflectionManager.GetAllChildren(baseType, inclusive: false);
    }

    public IEnumerable<Assembly> GetLoadedModules()
    {
        return _modLoader.LoadedModules;
    }

    public Assembly GetAssembly(Type type)
    {
        return type.Assembly;
    }

    public Type? GetBaseType(Type type)
    {
        return type.BaseType;
    }

    public Type[] GetTypes(Assembly assembly)
    {
        return assembly.GetTypes();
    }

    public Type? ResolveType(string assemblyQualifiedName)
    {
        return Type.GetType(assemblyQualifiedName);
    }

    public IEnumerable<Type> GetRegistryTypes(KsIntegrityRegistry registry)
    {
        switch (registry)
        {
            case KsIntegrityRegistry.EntitySystems:
                return _entitySystemManager.GetEntitySystemTypes();
            case KsIntegrityRegistry.Components:
                return _componentFactory.AllRegisteredTypes;
            case KsIntegrityRegistry.ConsoleCommands:
                return TypesOf(_consoleHost.AvailableCommands.Values);
            case KsIntegrityRegistry.Overlays:
                return TypesOf(_overlayManager.AllOverlays);
            case KsIntegrityRegistry.Dependencies:
                return _dependencyCollection.GetRegisteredTypes();
            default:
                return Array.Empty<Type>();
        }
    }

    private static List<Type> TypesOf<T>(IEnumerable<T> instances) where T : notnull
    {
        var types = new List<Type>();
        foreach (var instance in instances)
            types.Add(instance.GetType());

        return types;
    }

    public IEnumerable<Control> GetUiRoots()
    {
        return _userInterfaceManager.AllRoots;
    }

    public string GetStackTrace()
    {
        return Environment.StackTrace;
    }

    public string? GetStackTrace(Exception exception)
    {
        return exception.StackTrace;
    }

    public Type? GetThrowSiteType(Exception exception, out bool hasSite)
    {
        var site = exception.TargetSite;
        // Pattern, not operator: the sandbox does not allow MethodBase's or Assembly's equality operators.
        hasSite = site is not null;
        return site?.DeclaringType;
    }

    public string? GetSource(Exception exception)
    {
        return exception.Source;
    }

    public long GetTimestamp()
    {
        return Stopwatch.GetTimestamp();
    }

    public long TimestampFrequency => Stopwatch.Frequency;

    public bool UserDataIsDiskBacked => _resourceManager.UserData.GetType().FullName == DiskProviderTypeName;

    public bool UserDataExists(ResPath path)
    {
        return _resourceManager.UserData.Exists(path);
    }

    public void UserDataCreateDirectory(ResPath path)
    {
        _resourceManager.UserData.CreateDir(path);
    }

    public void UserDataDelete(ResPath path)
    {
        _resourceManager.UserData.Delete(path);
    }

    public Stream UserDataOpen(ResPath path, FileMode fileMode, FileAccess access, FileShare share)
    {
        return _resourceManager.UserData.Open(path, fileMode, access, share);
    }

    public void SendServerCommand(string text)
    {
        // With the session, as a command typed into the console goes. The reference launcher only filters
        // commands that carry one.
        _consoleHost.RemoteExecuteCommand(_playerManager.LocalSession, text);
    }

    public bool TryCallCanary(KsIntegrityCanary canary)
    {
        switch (canary)
        {
            case KsIntegrityCanary.ReceivedBwoink:
                _userInterfaceManager.GetUIController<AHelpUIController>().KsIntegrityCallReceivedBwoink();
                return true;
            default:
                return false;
        }
    }
}
