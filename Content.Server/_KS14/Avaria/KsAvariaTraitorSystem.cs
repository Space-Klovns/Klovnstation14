using Content.Server.Antag;
using Content.Server.Traitor.Uplink;
using Robust.Shared.Audio;
using Robust.Shared.Map;

namespace Content.Server._KS14.Avaria;

[RegisterComponent]
public sealed partial class KsAvariaTraitorRuleComponent : Component { }

/// <summary>Provides Avaria traitors with their own placeholder uplink catalogue.</summary>
public sealed partial class KsAvariaTraitorSystem : EntitySystem
{
    [Dependency] private UplinkSystem _uplink = default!;
    [Dependency] private AntagSelectionSystem _antag = default!;
    private static readonly SoundSpecifier Greeting = new SoundPathSpecifier("/Audio/Ambience/Antag/traitor_start.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<KsAvariaTraitorRuleComponent, AfterAntagEntitySelectedEvent>(OnSelected);
    }

    private void OnSelected(Entity<KsAvariaTraitorRuleComponent> entity, ref AfterAntagEntitySelectedEvent args)
    {
        var user = args.EntityUid;
        var store = Spawn("KsAvariaTraitorUplink", MapCoordinates.Nullspace);
        var message = Loc.GetString("ks-avaria-traitor-greeting");
        if (_uplink.TryAddEntityUplink(user, 20, out var code, _uplink.FindUplinkTarget(user), store))
            message += "\n" + Loc.GetString("traitor-role-uplink-code-short", ("code", string.Join("-", code!).Replace("sharp", "#")));
        else
        {
            if (EntityManager.IsQueuedForDeletion(store))
                store = Spawn("KsAvariaTraitorUplink", MapCoordinates.Nullspace);
            if (_uplink.TryImplantUplink(user, store, 20, false))
                message += "\n" + Loc.GetString("traitor-role-uplink-implant-short");
            else
            {
                QueueDel(store);
                Log.Error($"Failed to provide an Avaria uplink to {ToPrettyString(user)}.");
            }
        }
        _antag.SendBriefing(user, message, null, Greeting);
    }
}
