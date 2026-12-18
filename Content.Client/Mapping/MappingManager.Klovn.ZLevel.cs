using Content.Shared._KS14.Mapping;

namespace Content.Client.Mapping;

// Saving a whole z-level stack in one file, from the mapping screen.
public sealed partial class MappingManager
{
    private partial void InitializeStackSave()
    {
        _net.RegisterNetMessage<KsMappingSaveStackMessage>();
    }
}
