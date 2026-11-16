using System.Reflection;

namespace Content.Client._KS14.Integrity;

/// <summary>
///     What the type index makes of one type.
/// </summary>
internal enum KsIntegrityTypeVerdict : byte
{
    /// <summary>
    ///     Its reported assembly is trusted and defines it.
    /// </summary>
    Trusted,

    /// <summary>
    ///     Its reported assembly is trusted and does not define it. No honest <c>Type.Assembly</c> answers so.
    /// </summary>
    NotInReportedAssembly,

    /// <summary>
    ///     Its reported assembly is not a trusted one.
    /// </summary>
    ForeignAssembly,

    /// <summary>
    ///     Its reported assembly's types could not be listed, so nothing can be said.
    /// </summary>
    Unreadable,

    /// <summary>
    ///     Not a type an assembly lists: a generic parameter, say.
    /// </summary>
    NotApplicable,
}

/// <summary>
///     The evidence most probes read: which assemblies an unmodified client loads types from, and which types
///         each of them defines.
/// </summary>
/// <remarks>
///     It rests on one fact. For any type <c>T</c>, <c>T.Assembly.GetTypes()</c> contains <c>T</c>. A patch that
///         makes a hidden type report an innocent assembly breaks it, because that assembly does not define the
///         type; one that reports the true assembly names an assembly this index does not trust.
/// </remarks>
internal sealed class KsIntegrityTypeIndex
{
    private readonly IKsIntegritySurface _surface;

    private readonly HashSet<Assembly> _trustedAssemblies = new();
    private readonly HashSet<Assembly> _loadedModules = new();
    private readonly HashSet<string> _trustedAssemblyNames = new();
    private readonly Dictionary<Assembly, HashSet<Type>?> _definedTypes = new();
    private readonly Dictionary<Type, KsIntegrityTypeVerdict> _verdicts = new();
    private HashSet<string>? _typeNames;
    private bool _built;

    public KsIntegrityTypeIndex(IKsIntegritySurface surface)
    {
        _surface = surface;
    }

    /// <summary>
    ///     Forgets everything, for when an assembly has been loaded since.
    /// </summary>
    public void Invalidate()
    {
        _built = false;
        _trustedAssemblies.Clear();
        _loadedModules.Clear();
        _trustedAssemblyNames.Clear();
        _definedTypes.Clear();
        _verdicts.Clear();
        _typeNames = null;
    }

    private void EnsureBuilt()
    {
        if (_built)
            return;

        _built = true;

        foreach (var module in _surface.GetLoadedModules())
        {
            _loadedModules.Add(module);
            _trustedAssemblies.Add(module);
        }

        foreach (var anchor in KsIntegrityBaseline.TrustedAssemblyAnchors)
            _trustedAssemblies.Add(anchor.Assembly);

        foreach (var assembly in _trustedAssemblies)
        {
            if (NameOf(assembly) is { } name)
                _trustedAssemblyNames.Add(name);
        }
    }

    /// <summary>
    ///     An assembly's simple name, or null if it will not say.
    /// </summary>
    public static string? NameOf(Assembly assembly)
    {
        try
        {
            return assembly.GetName().Name;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public bool IsLoadedModule(Assembly assembly)
    {
        EnsureBuilt();
        return _loadedModules.Contains(assembly);
    }

    /// <summary>
    ///     Whether <paramref name="simpleName"/> is the name of a trusted assembly.
    /// </summary>
    public bool IsTrustedAssemblyName(string simpleName)
    {
        EnsureBuilt();
        return _trustedAssemblyNames.Contains(simpleName);
    }

    /// <summary>
    ///     The types <paramref name="assembly"/> defines, or null if it cannot list them.
    /// </summary>
    private HashSet<Type>? DefinedTypes(Assembly assembly)
    {
        if (_definedTypes.TryGetValue(assembly, out var known))
            return known;

        HashSet<Type>? defined;
        try
        {
            defined = new HashSet<Type>(_surface.GetTypes(assembly));
        }
        catch (Exception)
        {
            // An assembly with a type that fails to load cannot list any. Rare, and never a reason to accuse.
            defined = null;
        }

        _definedTypes[assembly] = defined;
        return defined;
    }

    /// <summary>
    ///     The type an assembly would list for <paramref name="type"/>: element types of arrays, pointers and
    ///         by-refs, and the definition of a constructed generic. Null for what no assembly lists.
    /// </summary>
    private static Type? Normalise(Type type)
    {
        while (type.HasElementType)
        {
            if (type.GetElementType() is not { } element)
                return null;

            type = element;
        }

        if (type.IsConstructedGenericType)
            type = type.GetGenericTypeDefinition();

        // Generic parameters have no full name, and no assembly lists them.
        return type.FullName == null ? null : type;
    }

    /// <summary>
    ///     Checks <paramref name="type"/> against the assembly it reports.
    /// </summary>
    /// <param name="type">Any type, from anywhere.</param>
    /// <param name="reportedAssembly">The assembly the type reports, if the verdict depends on one.</param>
    public KsIntegrityTypeVerdict Check(Type type, out Assembly? reportedAssembly)
    {
        reportedAssembly = null;
        if (Normalise(type) is not { } normalised)
            return KsIntegrityTypeVerdict.NotApplicable;

        EnsureBuilt();

        if (_verdicts.TryGetValue(normalised, out var cached))
        {
            if (cached != KsIntegrityTypeVerdict.Trusted)
                reportedAssembly = _surface.GetAssembly(normalised);

            return cached;
        }

        reportedAssembly = _surface.GetAssembly(normalised);

        KsIntegrityTypeVerdict verdict;
        if (!_trustedAssemblies.Contains(reportedAssembly))
            verdict = KsIntegrityTypeVerdict.ForeignAssembly;
        else if (DefinedTypes(reportedAssembly) is not { } defined)
            verdict = KsIntegrityTypeVerdict.Unreadable;
        else if (defined.Contains(normalised))
            verdict = KsIntegrityTypeVerdict.Trusted;
        else
            verdict = KsIntegrityTypeVerdict.NotInReportedAssembly;

        _verdicts[normalised] = verdict;
        return verdict;
    }

    /// <summary>
    ///     Whether a trusted assembly defines a type whose name, as a stack trace prints it, is
    ///         <paramref name="stackTypeName"/>.
    /// </summary>
    /// <remarks>
    ///     Lists every trusted assembly's types the first time, which takes milliseconds.
    /// </remarks>
    public bool KnowsStackTypeName(string stackTypeName)
    {
        EnsureBuilt();

        if (_typeNames == null)
        {
            _typeNames = new HashSet<string>();
            foreach (var assembly in _trustedAssemblies)
            {
                if (DefinedTypes(assembly) is not { } defined)
                    continue;

                foreach (var type in defined)
                {
                    // A stack trace prints a nested type with a dot where the full name has a plus.
                    if (type.FullName is { } fullName)
                        _typeNames.Add(fullName.Replace('+', '.'));
                }
            }
        }

        return _typeNames.Contains(stackTypeName);
    }
}
