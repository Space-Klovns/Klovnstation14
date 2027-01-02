using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared.Administration;
using Content.Shared.Eui;
using JetBrains.Annotations;

namespace Content.Server.Administration.UI
{
    [UsedImplicitly]
    public sealed partial class SetOutfitEui : BaseEui
    {
        [Dependency] private IAdminManager _adminManager = default!;
        private readonly NetEntity _target;

        public SetOutfitEui(NetEntity entity)
        {
            _target = entity;
            IoCManager.InjectDependencies(this);
        }

        public override void Opened()
        {
            base.Opened();

            StateDirty();
            _adminManager.OnPermsChanged += AdminManagerOnPermsChanged;
        }

        // KS14 start: the admin manager outlives this window
        public override void Closed()
        {
            base.Closed();

            _adminManager.OnPermsChanged -= AdminManagerOnPermsChanged;
        }
        // KS14 end

        public override EuiStateBase GetNewState()
        {
            return new SetOutfitEuiState
            {
                TargetNetEntity = _target,
            };
        }

        private void AdminManagerOnPermsChanged(AdminPermsChangedEventArgs obj)
        {
            // Close UI if user loses +ADMIN. // KS14: +FUN -> +ADMIN, as the command needs
            if (obj.Player == Player && !UserAdminFlagCheck(AdminFlags.Admin /* KS14: Fun -> Admin */))
            {
                Close();
            }
        }
        private bool UserAdminFlagCheck(AdminFlags flags)
        {
            return _adminManager.HasAdminFlag(Player, flags);
        }

    }
}
