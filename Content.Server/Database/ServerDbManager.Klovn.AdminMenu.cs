using System.Threading.Tasks;
using Content.Server._KS14.Administration.AdminMenu;

namespace Content.Server.Database;

// The F7 admin menu's queries, as the manager offers them: each runs on the database thread like the stock ones.
public partial interface IServerDbManager
{
    /// <summary>
    ///     One page of server bans for the admin menu's Bans page.
    /// </summary>
    Task<KsAdminBanPage> KsGetAdminMenuBansAsync(KsAdminBanQuery query);

    /// <summary>
    ///     What the admin menu's Players page shows about these accounts. The notes and the bans are only looked up when asked
    ///         for.
    /// </summary>
    Task<Dictionary<Guid, KsAdminPlayerRecord>> KsGetAdminMenuPlayerRecordsAsync(
        IReadOnlyCollection<Guid> userIds,
        bool includeNotes,
        bool includeBans,
        IReadOnlyDictionary<Guid, KsAdminLiveIdentity>? live = null);

    /// <summary>
    ///     The accounts that ever shared an address or hardware id with this one, from its whole connection history.
    /// </summary>
    Task<KsAdminPlayerConnections> KsGetAdminMenuPlayerConnectionsAsync(Guid userId);
}

public sealed partial class ServerDbManager
{
    public Task<KsAdminBanPage> KsGetAdminMenuBansAsync(KsAdminBanQuery query)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.KsGetAdminMenuBansAsync(query));
    }

    public Task<Dictionary<Guid, KsAdminPlayerRecord>> KsGetAdminMenuPlayerRecordsAsync(
        IReadOnlyCollection<Guid> userIds,
        bool includeNotes,
        bool includeBans,
        IReadOnlyDictionary<Guid, KsAdminLiveIdentity>? live = null)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.KsGetAdminMenuPlayerRecordsAsync(userIds, includeNotes, includeBans, live));
    }

    public Task<KsAdminPlayerConnections> KsGetAdminMenuPlayerConnectionsAsync(Guid userId)
    {
        DbReadOpsMetric.Inc();
        return RunDbCommand(() => _db.KsGetAdminMenuPlayerConnectionsAsync(userId));
    }
}
