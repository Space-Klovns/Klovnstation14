using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Content.Client._KS14.Integrity;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Integrity;

/// <summary>
///     A client for the integrity probes to look at, that answers either as an unmodified one does or, switch by
///         switch, as one patched by the reference cheat launcher does. A test cannot install hooks into the
///         process it shares with every other test, so each switch re-implements one of the launcher's hooks
///         from its source (SanabiLauncher at commit 03e5ee97): what it returns, not how it is installed.
/// </summary>
internal sealed class KsIntegrityFakeSurface : IKsIntegritySurface, IDisposable
{
    /// <summary>
    ///     A type the launcher would hide: one of its own, or a loaded mod's.
    /// </summary>
    public sealed class HiddenMod
    {
    }

    private static readonly string[] HiddenWords = { "Harmony", "Sanabi", "MonoMod" };

    private readonly Assembly _contentClient = typeof(KsIntegrityManager).Assembly;
    private readonly List<Assembly> _assemblies;
    private readonly ImmutableArray<Type> _allTypes;
    private readonly string _userDataRoot;
    private readonly ProxyVfs _proxyVfs = new();

    /// <summary>
    ///     DetectionVectorPatcher: every filtered call returns a collection it built, even with nothing removed.
    /// </summary>
    public bool RebuildResults;

    /// <summary>
    ///     Mods are loaded: <see cref="HiddenMod"/> is registered with the engine and in its inheritance cache,
    ///         missing from the filtered list of all types, and lies about its assembly (LieTypeAssembly).
    /// </summary>
    public bool ModsLoaded;

    /// <summary>
    ///     IsCallsiteThroughHiddenAssembly: every hooked getter walks the whole stack first.
    /// </summary>
    public bool WalkStackInHooks;

    /// <summary>
    ///     StackLineMentionsHidden: stack text loses every line containing a hidden word.
    /// </summary>
    public bool ScrubStacks;

    /// <summary>
    ///     Whether a patching library is loaded where a direct lookup finds it.
    /// </summary>
    public bool PatcherResolves;

    /// <summary>
    ///     BwoinkPatch: the canary's method is skipped outright.
    /// </summary>
    public bool SkipCanaryMethod;

    /// <summary>
    ///     UserDataPatch: user data is the launcher's in-memory file system.
    /// </summary>
    public bool VirtualUserData;

    /// <summary>
    ///     RceTripwirePatch: outgoing console commands the launcher does not know are dropped.
    /// </summary>
    public bool DropUnknownCommands;

    public KsIntegrityCanaryCounters Canaries;

    public readonly List<string> SentCommands = new();

    public KsIntegrityFakeSurface()
    {
        _assemblies = new List<Assembly> { _contentClient, typeof(Content.Shared._KS14.Integrity.KsIntegrityFinding).Assembly };
        _allTypes = _contentClient.GetTypes().ToImmutableArray();
        _userDataRoot = Path.Combine(Path.GetTempPath(), "ks_integrity_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_userDataRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_userDataRoot))
            Directory.Delete(_userDataRoot, true);
    }

    private bool IsHidden(Type type)
    {
        return type == typeof(HiddenMod) || type == typeof(ProxyVfs) || type == typeof(ProxyMemoryFileStream);
    }

    /// <summary>
    ///     What every hook of the launcher starts with: a walk of the whole stack, resolving each frame's method.
    /// </summary>
    private void HookPreamble()
    {
        if (!WalkStackInHooks)
            return;

        foreach (var frame in new StackTrace().GetFrames())
            _ = frame.GetMethod()?.DeclaringType?.Assembly;
    }

    public object GetAssemblyList()
    {
        HookPreamble();
        return RebuildResults ? _assemblies.ToArray() : _assemblies;
    }

    public IEnumerable<Type> FindAllTypes()
    {
        // The engine returns its ImmutableArray cache, boxed. The hook returns a list, with hidden types gone;
        // the fake's hidden type was never in this list to begin with.
        return RebuildResults ? _allTypes.ToList() : _allTypes;
    }

    public IEnumerable<Type> GetAllChildren(Type baseType)
    {
        // Not hooked, and the engine's cache builder is exempt from filtering: hidden types are in here.
        var children = _allTypes.Where(type => type != baseType && baseType.IsAssignableFrom(type)).ToList();
        if (ModsLoaded)
            children.Add(typeof(HiddenMod));

        return children;
    }

    public IEnumerable<Assembly> GetLoadedModules()
    {
        // Mods never enter the mod loader's list.
        return _assemblies;
    }

    public Assembly GetAssembly(Type type)
    {
        HookPreamble();
        // GetSurrogateAssembly: a hidden type reports Robust.Client.
        return IsHidden(type) ? typeof(IClyde).Assembly : type.Assembly;
    }

    public Type GetBaseType(Type type)
    {
        return type.BaseType;
    }

    public Type[] GetTypes(Assembly assembly)
    {
        var types = assembly.GetTypes();
        // The hook's collection expression: a plain Type[], minus hidden types.
        return RebuildResults ? types.Where(type => !IsHidden(type)).ToArray() : types;
    }

    public Type ResolveType(string assemblyQualifiedName)
    {
        return PatcherResolves ? typeof(HiddenMod) : null;
    }

    public IEnumerable<Type> GetRegistryTypes(KsIntegrityRegistry registry)
    {
        var types = new List<Type>();
        switch (registry)
        {
            case KsIntegrityRegistry.EntitySystems:
                types.AddRange(_allTypes.Where(type => typeof(EntitySystem).IsAssignableFrom(type)).Take(50));
                // A mod's systems are registered like anyone's, or they would not run.
                if (ModsLoaded)
                    types.Add(typeof(HiddenMod));
                break;

            case KsIntegrityRegistry.Dependencies:
                types.Add(typeof(IKsIntegritySurface));
                types.Add(typeof(List<EntityUid>));
                types.Add(typeof(string[]));
                break;
        }

        return types;
    }

    public IEnumerable<Control> GetUiRoots()
    {
        return Array.Empty<Control>();
    }

    private string Scrub(string stackTrace)
    {
        if (!ScrubStacks || stackTrace == null)
            return stackTrace;

        return string.Join('\n', stackTrace.Split('\n').Where(line => !HiddenWords.Any(line.Contains)));
    }

    public string GetStackTrace()
    {
        return Scrub(Environment.StackTrace);
    }

    public string GetStackTrace(Exception exception)
    {
        return Scrub(exception.StackTrace);
    }

    public Type GetThrowSiteType(Exception exception, out bool hasSite)
    {
        // Not hooked: the launcher marks its methods [StackTraceHidden] and scrubs stack text, and neither
        // touches what the exception object itself records.
        var site = exception.TargetSite;
        hasSite = site != null;
        return site?.DeclaringType;
    }

    public string GetSource(Exception exception)
    {
        return exception.Source;
    }

    public long GetTimestamp()
    {
        return Stopwatch.GetTimestamp();
    }

    public long TimestampFrequency => Stopwatch.Frequency;

    public bool UserDataIsDiskBacked => true;

    // What the engine's WritableDirProvider does, call for call.
    private string FullPath(ResPath path)
    {
        return Path.Combine(_userDataRoot, path.ToString().TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
    }

    public bool UserDataExists(ResPath path)
    {
        if (VirtualUserData)
            return _proxyVfs.Exists(Relative(path));

        var fullPath = FullPath(path);
        return Directory.Exists(fullPath) || File.Exists(fullPath);
    }

    public void UserDataCreateDirectory(ResPath path)
    {
        if (VirtualUserData)
            _proxyVfs.CreateDirectory(Relative(path));
        else
            Directory.CreateDirectory(FullPath(path));
    }

    public void UserDataDelete(ResPath path)
    {
        if (VirtualUserData)
        {
            _proxyVfs.Delete(Relative(path));
            return;
        }

        var fullPath = FullPath(path);
        if (Directory.Exists(fullPath))
            Directory.Delete(fullPath, true);
        else if (File.Exists(fullPath))
            File.Delete(fullPath);
    }

    public Stream UserDataOpen(ResPath path, FileMode fileMode, FileAccess access, FileShare share)
    {
        return VirtualUserData
            ? _proxyVfs.Open(Relative(path), fileMode, access)
            : File.Open(FullPath(path), fileMode, access, share);
    }

    private static string Relative(ResPath path)
    {
        return path.ToString().TrimStart('/');
    }

    public void SendServerCommand(string text)
    {
        if (!DropUnknownCommands)
            SentCommands.Add(text);
    }

    public bool TryCallCanary(KsIntegrityCanary canary)
    {
        // A prefix that returns false: the method's first line, which counts the call, never runs.
        if (!SkipCanaryMethod)
            Canaries.Touch(canary);

        return true;
    }

    /// <summary>
    ///     The launcher's in-memory file system, as far as the probes exercise it: its path lookup, which does not
    ///         descend past the first segment, and its open, which ignores the file mode.
    /// </summary>
    public sealed class ProxyVfs
    {
        private sealed class DirectoryNode
        {
            public readonly Dictionary<string, object> Entries = new();
        }

        private readonly DirectoryNode _root = new();

        private bool TryFindNodeAt(string path, out object node, DirectoryNode searchedNode = null)
        {
            searchedNode ??= _root;
            if (path == ".")
            {
                node = searchedNode;
                return true;
            }

            var segments = path.Split('/');
            var firstSegment = segments[0];
            if (segments.Length > 1)
            {
                // As in the original: the rest of the path is looked up in the same node, separator and all.
                if (searchedNode.Entries.ContainsKey(firstSegment))
                    return TryFindNodeAt(path[firstSegment.Length..], out node, searchedNode);
            }
            else if (searchedNode.Entries.TryGetValue(firstSegment, out node))
            {
                return true;
            }

            node = null;
            return false;
        }

        private DirectoryNode FindParentOf(string path)
        {
            var lastSeparator = path.LastIndexOf('/');
            var parent = lastSeparator < 0 ? "." : path[..lastSeparator];

            if (!TryFindNodeAt(parent, out var parentNode) || parentNode is not DirectoryNode parentDirectory)
                throw new DirectoryNotFoundException("Could not find a part of the path.");

            return parentDirectory;
        }

        private static string NameOf(string path)
        {
            return path[(path.LastIndexOf('/') + 1)..];
        }

        public bool Exists(string path)
        {
            return FindParentOf(path).Entries.ContainsKey(NameOf(path));
        }

        public void CreateDirectory(string path)
        {
            FindParentOf(path).Entries[NameOf(path)] = new DirectoryNode();
        }

        public void Delete(string path)
        {
            if (Exists(path))
                FindParentOf(path).Entries.Remove(NameOf(path));
        }

        public Stream Open(string path, FileMode fileMode, FileAccess access)
        {
            if (!TryFindNodeAt(path, out var node) || node is not MemoryStream existing)
            {
                // "We are making a new file", whatever the mode says.
                var created = new MemoryStream();
                FindParentOf(path).Entries[NameOf(path)] = created;
                return new ProxyMemoryFileStream(created);
            }

            if (fileMode == FileMode.CreateNew)
                throw new IOException("The file already exists.");

            // The existing buffer, at position zero, whatever the mode says.
            return new ProxyMemoryFileStream(existing);
        }
    }

    public sealed class ProxyMemoryFileStream : Stream
    {
        private readonly MemoryStream _backer;
        private long _position;

        public ProxyMemoryFileStream(MemoryStream backer)
        {
            _backer = backer;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => _backer.Length;

        public override long Position
        {
            get => _position;
            set => _position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            _backer.Position = _position;
            var read = _backer.Read(buffer, offset, count);
            _position = _backer.Position;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            _position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                _ => _backer.Length + offset,
            };

            return _position;
        }

        public override void SetLength(long value)
        {
            _backer.SetLength(value);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _backer.Position = _position;
            _backer.Write(buffer, offset, count);
            _position = _backer.Position;
        }
    }
}
