using System.Threading.Tasks;
using Content.Shared._KS14.Mapping;

namespace Content.Client.Mapping;

// Saving a whole z-level stack in one file, from the mapping screen.
public sealed partial class MappingManager
{
    private partial void InitializeStackSave()
    {
        _net.RegisterNetMessage<KsMappingSaveStackMessage>();
    }

    /// <summary>
    ///     Asks the server for every level of the stack the mapper is on, and saves them in one file.
    /// </summary>
    public async Task SaveStack()
    {
        await SaveMapMessage(new KsMappingSaveStackMessage());
    }
}
