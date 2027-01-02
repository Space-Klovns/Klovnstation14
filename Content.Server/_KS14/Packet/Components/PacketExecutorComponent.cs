using Content.Server._KS14.Packet.Scripting;
using Content.Shared.DeviceLinking;
using Content.Shared._KS14.Packets.Widgets;
using Jint.Native;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._KS14.Packet.Components;

/// <summary>
/// Handles the execution of JavaScript commands (see jint part of <see cref="PacketModule"/>).
/// Can't work without <see cref="PacketNetworkComponent"/>, Frequencies 0-10 are reserved for executors.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class PacketExecutorComponent : Component
{
    /// <summary>
    /// Modules that will be loaded when engine initializes.
    /// <see cref="PacketModule"/>
    /// </summary>
    [DataField]
    public List<string> Modules = new();

    /// <summary>
    /// Modules loaded besides <see cref="Modules"/>, from the items in the executor's slots when it was last reloaded.
    /// </summary>
    [DataField]
    public List<string> SlotModules = new();

    /// <summary>
    /// Next message(s) to be logged. Logged message(s) are checked every tick.
    /// </summary>
    [DataField]
    public string Log = "";

    /// <summary>
    /// Currently saved command for next execution(s).
    /// </summary>
    [DataField]
    public string Command = "";

    /// <summary>
    /// How much time should person wait between executions?
    /// </summary>
    [DataField]
    public TimeSpan ExecutionCooldown = TimeSpan.FromSeconds(5);

    /// <summary>
    /// When the executor can run code again. A time and not a countdown, so it passes whether or not the executor
    /// has an engine to update.
    /// </summary>
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextExecutionTime;

    /// <summary>
    /// Maximum amount of characters command can have to be executed or saved.
    /// </summary>
    [DataField]
    public int MaxCommandLength = 36500;

    /// <summary>
    /// Sound that will be played if execution attempt fails (Due to cooldown or code being too long).
    /// </summary>
    [DataField]
    public SoundSpecifier? ExecutionFailSound;


    /// <summary>
    /// How many bytes a script may allocate between two waits. A program as long as <see cref="MaxCommandLength"/> takes about
    /// half of it just to start. A change counts from the next KILL or LOAD on.
    /// </summary>
    [DataField]
    public int MemoryAllocation = 1024 * 1536; // 1.5MB

    /// <summary>
    /// How many bytes the executor's scripts may allocate together before it is restarted, which ends its program. Bounds what
    /// they can keep. Far more than an ordinary program needs in a round. A change counts from the next KILL or LOAD on.
    /// </summary>
    [DataField]
    public long EngineMemoryAllocation = 1024 * 1024 * 256; // 256MB

    /// <summary>
    /// How long the server waits for a script between two of the script's own waits. A change counts at once, but for regular
    /// expressions only from the next KILL or LOAD on.
    /// </summary>
    [DataField]
    public TimeSpan StepTimeLimit = TimeSpan.FromSeconds(0.25);

    /// <summary>
    /// The part of the server's time that the executor's scripts may take in the long run. Past it, they wait longer
    /// and signals and buttons are ignored.
    /// </summary>
    [DataField]
    public float ScriptTimeShare = 0.1f;

    /// <summary>
    /// The time that scripts took and that <see cref="ScriptTimeShare"/> hasn't made up for yet.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), Access(typeof(PacketSystem), Other = AccessPermissions.ReadExecute)]
    public ScriptTimeDebt ScriptTimeDebt = new();

    /// <summary>
    /// How many things all scripts of the executor together can wait for at once.
    /// </summary>
    [DataField]
    public int MaxWaits = 128;

    /// <summary>
    /// How many characters and elements there can be in one value that a script gives to a method or an object of the game.
    /// A change counts from the next KILL or LOAD on.
    /// </summary>
    [DataField]
    public int MaxGivenSize = 16384;

    /// <summary>
    /// How much sent data is kept until a script takes it. The rest is lost.
    /// </summary>
    [DataField]
    public int MaxWaitingData = 64;

    /// <summary>
    /// How many characters and elements there can be in the data that is kept, together.
    /// </summary>
    [DataField]
    public int MaxWaitingDataSize = 65536;

    /// <summary>
    /// How many characters are logged in one tick.
    /// </summary>
    [DataField]
    public int MaxLogLength = 16384;

    /// <summary>
    /// Maximum amount of statements per execution. A change counts from the next KILL or LOAD on.
    /// </summary>
    [DataField]
    public int MaximumExecutionStatements = 1000;

    /// <summary>
    /// How long a script can go on waiting for things, counted from when it was run.
    /// </summary>
    [DataField]
    public TimeSpan ScriptTimeout = TimeSpan.FromSeconds(40);

    /// <summary>
    /// Name for sink ports. You should create prototypes for those based on PortCount (SignalPortNaming+PortNumber)
    /// </summary>
    [DataField]
    public string SignalPortNaming = "ExecutorPort";

    /// <summary>
    /// How much sink ports can executor use?
    /// </summary>
    [DataField]
    public int PortCount = 7;

    /// <summary>
    /// Ports that executor currently listens to. Contains JS function.
    /// </summary>
    [DataField]
    public Dictionary<ProtoId<SinkPortPrototype>, JsValue> ListeningPorts = [];

    /// <summary>
    /// This is responsible for debug logging (<see cref="PacketModule"/> & other future features.
    /// </summary>
    [DataField]
    public bool DebugState;

    [DataField]
    public bool UnloadState;

    [DataField]
    public int MaxWidgetCount = 6;

    /// <summary>
    /// How deep a script can nest elements inside a widget.
    /// </summary>
    [DataField]
    public int MaxWidgetDepth = 8;

    /// <summary>
    /// How many elements one widget can have, itself and nested ones included.
    /// </summary>
    [DataField]
    public int MaxWidgetElements = 128;

    /// <summary>
    /// How many characters one widget can have, with everything inside it.
    /// </summary>
    [DataField]
    public int MaxWidgetText = 16384;

    /// <summary>
    /// How long after a widget button's click the next one is ignored. Every click runs a script, so this bounds
    /// how many a client can start. Much shorter than <see cref="ExecutionCooldown"/>, for control panels to be usable.
    /// </summary>
    [DataField]
    public TimeSpan WidgetButtonCooldown = TimeSpan.FromSeconds(0.2);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextWidgetButtonTime;

    /// <summary>
    /// How many text edits' contents a client can send with one button click.
    /// </summary>
    [DataField]
    public int MaxWidgetArguments = 32;

    /// <summary>
    /// Maximum amount of characters in one text edit's contents sent with a button click.
    /// </summary>
    [DataField]
    public int MaxWidgetArgumentLength = 4096;

    [DataField]
    public Dictionary<string, Widget> Widgets = new();

    /// <summary>
    /// What to send to clients at the end of the tick.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), Access(typeof(PacketSystem), Other = AccessPermissions.ReadExecute)]
    public WidgetMessages WidgetMessages = new();
}
