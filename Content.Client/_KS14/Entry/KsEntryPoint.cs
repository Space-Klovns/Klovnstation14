using System.Linq;
using Content.Client._KS14.AdminMusic;
using Content.Client._KS14.Integrity;
using Content.Client._KS14.IoC;
using Content.Client._KS14.TTS;
using Content.Client._KS14.Voice;
using Content.Shared._KS14.IoC;
using Content.Shared.CCVar;
using Robust.Client;
using Robust.Shared.Configuration;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._KS14.Entry;

internal sealed partial class KsEntryPoint : GameClient
{
    internal const string ConfigPresetsDir = "/ConfigPresets/";
    private const string ConfigPresetsDirBuild = $"{ConfigPresetsDir}Build/";

    [Dependency] private IConfigurationManager _configurationManager = default!;
    [Dependency] private IResourceManager _resourceManager = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private IBaseClient _baseClient = default!;
    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private SystemCollectionHookManager _systemCollectionHookManager = default!;
    [Dependency] private KsAdminMusicManager _adminMusicManager = default!;
    [Dependency] private KsVoiceNetManager _voiceNetManager = default!;
    [Dependency] private KsTtsPreviewManager _ttsPreviewManager = default!;
    [Dependency] private KsIntegrityManager _integrityManager = default!;

    public override void PreInit()
    {
        base.PreInit();
        KsClientContentIoC.Register(Dependencies);
    }

    public override void Init()
    {
        base.Init();
        Dependencies.BuildGraph();
        Dependencies.InjectDependencies(this);

        LoadConfigPresets();
        RegisterIgnoredPrototypes();

        _adminMusicManager.Initialise();
        _voiceNetManager.Initialize();
        _ttsPreviewManager.Initialize();
        _integrityManager.Initialize();
    }

    /// <summary>
    ///     Server-only fork prototype kinds, which the client would otherwise fail to load.
    /// </summary>
    private void RegisterIgnoredPrototypes()
    {
        _prototypeManager.RegisterIgnore("speczone");
        _prototypeManager.RegisterIgnore("packetFrequency");
        _prototypeManager.RegisterIgnore("ksLlmPersona");
        _prototypeManager.RegisterIgnore("ksLlmTool");
    }

    // LCDC FUTURE: Remove this if configpresets gets to client on upstream
    private void LoadConfigPresets()
    {
        var sawmill = _logManager.GetSawmill("configpreset");
        var presets = _configurationManager.GetCVar(CCVars.ConfigPresets).Split(',').ToList();
        presets.Add("KS14/ks14_base");

        foreach (var preset in presets)
        {
            if (preset.IsWhiteSpace())
                continue;

            var path = $"{ConfigPresetsDir}{preset}.toml";
            if (!_resourceManager.TryContentFileRead(path, out var file))
            {
                sawmill.Error("Unable to load config preset {Preset}!", path);
                continue;
            }

            _configurationManager.LoadDefaultsFromTomlStream(file);
            sawmill.Info("Loaded config preset: {Preset}", path);
        }
    }

    public override void PostInit()
    {
        base.Init();
        _baseClient.PlayerJoinedServer += (_, _) => _systemCollectionHookManager.TryInit();
    }

    public override void Update(ModUpdateLevel level, FrameEventArgs frameEventArgs)
    {
        base.Update(level, frameEventArgs);

        if (level == ModUpdateLevel.FramePostEngine)
            _integrityManager.FrameUpdate();
    }

    public override void Shutdown()
    {
        _adminMusicManager.Shutdown();
        _ttsPreviewManager.Shutdown();

        base.Shutdown();
    }
}
