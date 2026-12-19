using System.IO;
using Content.Server._KS14.ZLevel.Mapping;
using Content.Shared.Administration;
using Content.Shared.Mapping;
using Content.Shared._KS14.Mapping;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Network;
using Robust.Shared.Serialization;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Content.Server.Mapping;

// Saving a whole z-level stack in one file, from the mapping screen.
public sealed partial class MappingManager
{
    private partial void InitializeStackSave()
    {
#if !FULL_RELEASE
        _net.RegisterNetMessage<KsMappingSaveStackMessage>(OnMappingSaveStack);
#endif
    }

#if !FULL_RELEASE
    private void OnMappingSaveStack(KsMappingSaveStackMessage message)
    {
        try
        {
            if (!TryGetSavingMap(message.MsgChannel, out var mapUid))
                return;

            var memberUids = new HashSet<EntityUid>();
            _systems.GetEntitySystem<KsZLevelStackFileSystem>().GetStackOrSelf(mapUid, memberUids);

            SendMapData(message.MsgChannel, memberUids);
        }
        catch (Exception e)
        {
            _sawmill.Error($"Error saving z-level stack in mapping mode:\n{e}");
            _net.ServerSendMessage(new MappingSaveMapErrorMessage(), message.MsgChannel);
        }
    }
#endif

    /// <summary>
    ///     The map the sender is on, if the sender may save maps.
    /// </summary>
    private bool TryGetSavingMap(INetChannel channel, out EntityUid mapUid)
    {
        mapUid = default;
        if (!_players.TryGetSessionByChannel(channel, out var session) ||
            !_admin.IsAdmin(session, true) ||
            !_admin.HasAdminFlag(session, AdminFlags.Host) ||
            !_ent.TryGetComponent(session.AttachedEntity, out TransformComponent? xform) ||
            xform.MapUid is not { } uid)
        {
            return false;
        }

        mapUid = uid;
        return true;
    }

    /// <summary>
    ///     Serialises <paramref name="entityUids"/> and everything on them as one file, and sends its text.
    /// </summary>
    private void SendMapData(INetChannel channel, HashSet<EntityUid> entityUids)
    {
#if !FULL_RELEASE
        var sys = _systems.GetEntitySystem<MapLoaderSystem>();
        var data = sys.SerializeEntitiesRecursive(entityUids).Node;
        var document = new YamlDocument(data.ToYaml());
        var stream = new YamlStream { document };
        var writer = new StringWriter();
        stream.Save(new YamlMappingFix(new Emitter(writer)), false);

        var msg = new MappingMapDataMessage()
        {
            Context = _zstd,
            Yml = writer.ToString()
        };
        _net.ServerSendMessage(msg, channel);
#endif
    }
}
