using System.IO;
using System.Linq;
using Content.Shared._KS14.IoC;
using Content.Shared._KS14.RadioLocalization;
using Content.Shared.Localizations;
using Robust.Shared.Collections;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.Shared.Utility;

namespace Content.Shared._KS14.Entry;

// TODO KS14 PARTIALS: per-file name prefixes or something to denote them being partial (maybe .partial.yml file extension)
public sealed partial class KsEntryPoint : GameShared
{
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;

    private readonly ResPath[] _replacementDirectories = [
        new("/_KsModule_ReplacedPrototypes/")
    ];

    /// <summary>
    ///     Files or directories outside a <see cref="PartialsFolderName"/> folder whose prototypes combine with existing
    ///         ones of the same id instead of throwing a duplicate-id error (see
    ///         <see cref="IPrototypeManager.PartialDirectory"/>). Kept narrow on purpose: anywhere listed here, an
    ///         accidental duplicate id silently merges rather than failing the load.
    /// </summary>
    public static readonly ResPath[] PartialPrototypePaths = [
        new("/Prototypes/_KsModule/Lobby/soundcollection.yml"),
        new("/Prototypes/_KsModule/Lobby/soundcollection.partial.yml"),
    ];

    /// <summary>
    ///     Every file under a folder of this name, at any depth below <c>/Prototypes/</c>, is partial without being
    ///         listed.
    /// </summary>
    public const string PartialsFolderName = "Partials";

    /// <summary>
    ///     Whether a resource path lies inside a <see cref="PartialsFolderName"/> folder. Shared with packaging, which
    ///         must treat the same files as partial.
    /// </summary>
    public static bool IsInPartialsFolder(string path)
    {
        return path.Contains(ResPath.Separator + PartialsFolderName + ResPath.Separator, StringComparison.Ordinal);
    }

    private readonly ResPath[] _partialOwnerPaths = [
        new("/Prototypes/"),
        new("/Audio/_KsModule/"),
        new("/Maps/_KsModule/"),
    ];

    private ISawmill _sawmill = null!;

    public override void PreInit()
    {
        base.PreInit();
        KsSharedContentIoC.Register(Dependencies);
    }

    public override void Init()
    {
        base.Init();
        Dependencies.BuildGraph();
        Dependencies.InjectDependencies(this);

        _sawmill = Logger.GetSawmill("ks.shared.entrypoint");

        // Every file in a Partials folder under each of _partialOwnerPaths is partial: no listing needed.
        foreach (var partialOwnerPath in _partialOwnerPaths)
        {
            foreach (var subPath in _resourceManager.ContentFindFiles(partialOwnerPath))
            {
                if (!IsInPartialsFolder(subPath.CanonPath))
                    continue;

                _prototypeManager.PartialFile(subPath, 0);
            }
        }

        // Before prototypes load, which is the only time the prototype manager reads these.
        foreach (var partialPath in PartialPrototypePaths)
        {
            if (string.IsNullOrEmpty(partialPath.Extension))
                _prototypeManager.PartialDirectory(partialPath, 0);
            else
                _prototypeManager.PartialFile(partialPath, 0);
        }
    }

    public override void PostInit()
    {
        base.PostInit();

        // Kindly wait until IPrototypeManager is all set up

        foreach (var replacementDirectory in _replacementDirectories)
            DoPrototypeReplacements(replacementDirectory);

        Dependencies.Resolve<ContentLocalizationManager>().InitializePrototypeNameCaches();
        Dependencies.Resolve<ContentLocalizationManager>().InitializeCultures();
        Dependencies.Resolve<KsRadioLocalization>().Initialize();
    }

    public override void Shutdown()
    {
        _systemCollectionHookManager.Reset();
        base.Shutdown();
    }

    private void DoPrototypeReplacements(ResPath replacementDirectory)
    {
        var sequences = new ValueList<(SequenceDataNode, TextReader)>();
        try
        {
            if (!TrySearchDirectory(replacementDirectory, ref sequences))
                return;
        }
        catch (Exception ex)
        {
            _sawmill.Error($"Caught exception when trying to search directory {replacementDirectory} for prototype replacements! Processing has been aborted. Exception: {ex}");
            return;
        }

        // Accumulated across every file, since it all gets reloaded in one go at the end.
        var modifiedDict = new Dictionary<Type, HashSet<string>>();

        foreach (var (sequence, reader) in sequences)
        {
            foreach (var node in sequence.Sequence)
            {
                var prototypeNode = (MappingDataNode)node;
                var prototypeKind = _prototypeManager.GetKindType(prototypeNode.Get<ValueDataNode>("type").Value)!;
                var prototypeId = prototypeNode.Get<ValueDataNode>(IdDataFieldAttribute.Name).Value!;

                // there's no HasIndex that takes Type
                // TODO LCDC ENGINE: IPrototypeManager.HasIndex(Type kind, string id)...
                if (!_prototypeManager.TryIndex(prototypeKind, prototypeId, out _))
                {
                    _sawmill.Error($"Tried to replace prototype of kind {prototypeKind.Name} and id {prototypeId}, however it did not exist!");
                    continue;
                }

                modifiedDict.GetOrNew(prototypeKind).Add(prototypeId);
            }

            _prototypeManager.LoadFromStream(reader, overwrite: true, modifiedDict);
            reader.Dispose();
        }

        _sawmill.Debug($"Replaced {sequences.Count} file(s) worth of prototypes");

        if (modifiedDict.Count == 0)
            return;

        // NOT ResolveResults(). That re-instantiates every prototype of every kind from their raw mappings
        // (not just the replaced ones) and raises no PrototypesReloadedEventArgs, so anything that cached a
        // prototype reference during system init - e.g. AtmosphereSystem's GasReactionPrototype array, whose
        // effects we inject dependencies into - silently keeps pointing at orphaned objects that never get
        // re-injected, and the sim then runs those instead. ReloadPrototypes() only touches what we actually
        // replaced (plus its inheritance children) and raises the event so those caches can refresh.
        _prototypeManager.ReloadPrototypes(modifiedDict);
    }

    // its not copypasta its assetflip
    /// <summary>
    ///     MAKE SURE TO DISPOSE THE READER THAT GETS RETURNED!!!!
    /// </summary>
    private bool TrySearchDirectory(ResPath replacementDirectory, ref ValueList<(SequenceDataNode, TextReader)> sequences)
    {
        foreach (var path in _resourceManager.ContentFindFiles(replacementDirectory))
        {
            // Ignore non-yml files
            if (path.Extension != "yml")
                continue;

            var stream = _resourceManager.ContentFileRead(path);

            // leave open, so that the BaseStream can be used later
            var tempReader = new StreamReader(stream, EncodingHelpers.UTF8, leaveOpen: true);
            if (DataNodeParser.ParseYamlStream(tempReader).FirstOrDefault()?.Root is not SequenceDataNode rootNode)
            {
                // we didn't end up using it
                tempReader.BaseStream.Dispose();
                continue;
            }

            // technically could set basestream.position to 0 and DiscardBufferedData() on the reader. However DiscardBufferedData is out of sandbox.
            //      So, instead make a new StreamReader and seek to origin
            // TODO LCDC ENGINE: add DiscardBufferedData to sandbox

            var longTermReader = new StreamReader(tempReader.BaseStream, EncodingHelpers.UTF8);
            longTermReader.BaseStream.Seek(0, SeekOrigin.Begin); // reset to origin

            sequences.Add((rootNode, longTermReader));
        }

        return true;
    }
}
