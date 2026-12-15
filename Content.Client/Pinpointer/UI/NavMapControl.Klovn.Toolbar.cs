using Robust.Client.UserInterface;

namespace Content.Client.Pinpointer.UI;

public partial class NavMapControl
{
    private Control KsToolbar = default!;

    public Control TakeKsToolbar()
    {
        KsToolbar.Orphan();
        return KsToolbar;
    }
}
