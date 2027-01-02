using Content.Shared._KS14.PopupLocalization;
using Content.Server.Administration.Logs;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Piping;
using Content.Shared.Atmos.Piping.Components;
using Content.Shared.Atmos.Piping.Trinary.Components;
using Content.Shared.Audio;
using Content.Shared.Database;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using JetBrains.Annotations;
using Robust.Server.GameObjects;
using Robust.Shared.Player;
using Content.Server._KS14.Atmos.Piping.Trinary.Components;
using Content.Shared._KS14.Atmos.Piping.Trinary.Components;
using Content.Shared.Atmos.Components;

namespace Content.Server._KS14.Atmos.Piping.Trinary.EntitySystems
{
    [UsedImplicitly]
    public sealed partial class MolarMixerSystem : EntitySystem
    {
        [Dependency] private UserInterfaceSystem _userInterfaceSystem = default!;
        [Dependency] private IAdminLogManager _adminLogger = default!;
        [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
        [Dependency] private KsTransferThermoSystem _transferThermoSystem = default!;
        [Dependency] private SharedAmbientSoundSystem _ambientSoundSystem = default!;
        [Dependency] private SharedAppearanceSystem _appearance = default!;
        [Dependency] private NodeContainerSystem _nodeContainer = default!;
        [Dependency] private SharedPopupSystem _popup = default!;

        [SubscribeLocalEvent]
        private void OnInit(EntityUid uid, MolarMixerComponent mixer, ComponentInit args)
        {
            UpdateAppearance(uid, mixer);
        }

        [SubscribeLocalEvent]
        private void OnMixerUpdated(EntityUid uid, MolarMixerComponent mixer, ref AtmosDeviceUpdateEvent args)
        {
            _ambientSoundSystem.SetAmbience(uid, TryMix(uid, mixer));
        }

        /// <summary>
        ///     Moves one update's worth of gas from the inlets to the outlet: the whole target flow, however long the update took.
        /// </summary>
        /// <returns>Whether anything moved.</returns>
        private bool TryMix(EntityUid uid, MolarMixerComponent mixer)
        {
            if (!mixer.Enabled
                || !_nodeContainer.TryGetNodes(uid, mixer.InletOneName, mixer.InletTwoName, mixer.OutletName, out PipeNode? inletOne, out PipeNode? inletTwo, out PipeNode? outlet))
                return false;

            // One update can overshoot the maximum pressure several times over. That is accepted: a pump regulates it better.
            if (outlet.Air.Pressure >= Atmospherics.MaxOutputPressure)
                return false;

            // The flow and the ratio are of gas and vapor, with liquid swept along in whatever share of them is taken, or of the
            //     liquid from an inlet with nothing else.
            var inletOneMoles = inletOne.Air.KsDrawableMoles;
            var inletTwoMoles = inletTwo.Air.KsDrawableMoles;
            var transferMolesOne = mixer.TargetMolarFlow * mixer.InletOneConcentration;
            var transferMolesTwo = mixer.TargetMolarFlow - transferMolesOne;

            // With an inlet set to 100%, this is a pump: it moves what there is, even if undersupplied. The gas mixer does too.
            if (mixer.InletOneConcentration <= 0f)
            {
                transferMolesOne = 0f;
                transferMolesTwo = MathF.Min(transferMolesTwo, inletTwoMoles);
            }
            else if (mixer.InletOneConcentration >= 1f)
            {
                transferMolesOne = MathF.Min(transferMolesOne, inletOneMoles);
                transferMolesTwo = 0f;
            }
            else if (inletOneMoles < transferMolesOne || inletTwoMoles < transferMolesTwo)
            {
                // Undersupplied: move less of both, to keep the ratio.
                var supplied = MathF.Min(inletOneMoles / transferMolesOne, inletTwoMoles / transferMolesTwo);
                transferMolesOne *= supplied;
                transferMolesTwo *= supplied;
            }

            // The gas may overshoot, but liquid coming along would pack the outlet solid.
            var fit = _atmosphereSystem.KsMixShareThatFits(inletOne.Air, transferMolesOne, inletTwo.Air, transferMolesTwo, outlet.Air, Atmospherics.MaxOutputPressure);
            transferMolesOne *= fit;
            transferMolesTwo *= fit;

            var transferredOne = TryTransfer(uid, inletOne.Air, outlet.Air, transferMolesOne);
            var transferredTwo = TryTransfer(uid, inletTwo.Air, outlet.Air, transferMolesTwo);
            return transferredOne || transferredTwo;
        }

        private bool TryTransfer(EntityUid uid, GasMixture inlet, GasMixture outlet, float moles)
        {
            if (moles <= 0f || inlet.Temperature <= 0f)
                return false;

            var inletPressure = inlet.Pressure;
            var removed = inlet.KsRemoveGasShare(moles);
            _transferThermoSystem.Apply(removed, inletPressure, outlet.Pressure, doesWork: true, deviceUid: uid);
            _atmosphereSystem.Merge(outlet, removed);
            return true;
        }

        [SubscribeLocalEvent]
        private void OnMixerLeaveAtmosphere(EntityUid uid, MolarMixerComponent mixer, ref AtmosDeviceDisabledEvent args)
        {
            mixer.Enabled = false;

            DirtyUI(uid, mixer);
            UpdateAppearance(uid, mixer);
            _userInterfaceSystem.CloseUi(uid, MolarMixerUiKey.Key);
        }

        [SubscribeLocalEvent]
        private void OnMixerActivate(EntityUid uid, MolarMixerComponent mixer, ActivateInWorldEvent args)
        {
            if (args.Handled || !args.Complex)
                return;

            if (!TryComp(args.User, out ActorComponent? actor))
                return;

            if (Transform(uid).Anchored)
            {
                _userInterfaceSystem.OpenUi(uid, MolarMixerUiKey.Key, actor.PlayerSession);
                DirtyUI(uid, mixer);
            }
            else
            {
                _popup.PopupCursor(KsPopupMessage.Create("comp-gas-mixer-ui-needs-anchor"), args.User);
            }

            args.Handled = true;
        }

        private void DirtyUI(EntityUid uid, MolarMixerComponent? mixer)
        {
            if (!Resolve(uid, ref mixer))
                return;

            _userInterfaceSystem.SetUiState(uid, MolarMixerUiKey.Key,
                new MolarMixerBoundUserInterfaceState(Comp<MetaDataComponent>(uid).EntityName, mixer.TargetMolarFlow, mixer.Enabled, mixer.InletOneConcentration));
        }

        private void UpdateAppearance(EntityUid uid, MolarMixerComponent? mixer = null, AppearanceComponent? appearance = null)
        {
            if (!Resolve(uid, ref mixer, ref appearance, false))
                return;

            _appearance.SetData(uid, FilterVisuals.Enabled, mixer.Enabled, appearance);
        }

        [SubscribeLocalEvent]
        private void OnToggleStatusMessage(EntityUid uid, MolarMixerComponent mixer, MolarMixerToggleStatusMessage args)
        {
            mixer.Enabled = args.Enabled;
            _adminLogger.Add(LogType.AtmosPowerChanged, LogImpact.Medium,
                $"{ToPrettyString(args.Actor):player} set the power on {ToPrettyString(uid):device} to {args.Enabled}");
            DirtyUI(uid, mixer);
            UpdateAppearance(uid, mixer);
        }

        [SubscribeLocalEvent]
        private void OnOutputMolarFlowChangeMessage(EntityUid uid, MolarMixerComponent mixer, MolarMixerChangeOutputMolarFlowMessage args)
        {
            mixer.TargetMolarFlow = Math.Clamp(args.MolarFlow, 0f, mixer.MaxTargetMolarFlow);
            _adminLogger.Add(LogType.AtmosRatioChanged, LogImpact.Medium,
                $"{ToPrettyString(args.Actor):player} set the molar flow on {ToPrettyString(uid):device} to {args.MolarFlow} mol per atmos cycle");
            DirtyUI(uid, mixer);
        }

        [SubscribeLocalEvent]
        private void OnChangeNodePercentageMessage(EntityUid uid, MolarMixerComponent mixer,
            MolarMixerChangeNodePercentageMessage args)
        {
            float nodeOne = Math.Clamp(args.NodeOne, 0f, 100.0f) / 100.0f;
            mixer.InletOneConcentration = nodeOne;
            mixer.InletTwoConcentration = 1.0f - mixer.InletOneConcentration;
            _adminLogger.Add(LogType.AtmosRatioChanged, LogImpact.Medium,
                $"{ToPrettyString(args.Actor):player} set the ratio on {ToPrettyString(uid):device} to {mixer.InletOneConcentration}:{mixer.InletTwoConcentration}");
            DirtyUI(uid, mixer);
        }

        /// <summary>
        /// Returns the gas mixture for the gas analyzer
        /// </summary>
        [SubscribeLocalEvent]
        private void OnMixerAnalyzed(EntityUid uid, MolarMixerComponent component, GasAnalyzerScanEvent args)
        {
            args.GasMixtures ??= new List<(string, GasMixture?)>();

            // multiply by volume fraction to make sure to send only the gas inside the analyzed pipe element, not the whole pipe system
            if (_nodeContainer.TryGetNode(uid, component.InletOneName, out PipeNode? inletOne) && inletOne.Air.Volume != 0f)
            {
                var inletOneAirLocal = inletOne.Air.Clone();
                inletOneAirLocal.Multiply(inletOne.Volume / inletOne.Air.Volume);
                inletOneAirLocal.Volume = inletOne.Volume;
                args.GasMixtures.Add(($"{inletOne.CurrentPipeDirection} {Loc.GetString("gas-analyzer-window-text-inlet")}", inletOneAirLocal));
            }
            if (_nodeContainer.TryGetNode(uid, component.InletTwoName, out PipeNode? inletTwo) && inletTwo.Air.Volume != 0f)
            {
                var inletTwoAirLocal = inletTwo.Air.Clone();
                inletTwoAirLocal.Multiply(inletTwo.Volume / inletTwo.Air.Volume);
                inletTwoAirLocal.Volume = inletTwo.Volume;
                args.GasMixtures.Add(($"{inletTwo.CurrentPipeDirection} {Loc.GetString("gas-analyzer-window-text-inlet")}", inletTwoAirLocal));
            }
            if (_nodeContainer.TryGetNode(uid, component.OutletName, out PipeNode? outlet) && outlet.Air.Volume != 0f)
            {
                var outletAirLocal = outlet.Air.Clone();
                outletAirLocal.Multiply(outlet.Volume / outlet.Air.Volume);
                outletAirLocal.Volume = outlet.Volume;
                args.GasMixtures.Add((Loc.GetString("gas-analyzer-window-text-outlet"), outletAirLocal));
            }

            args.DeviceFlipped = inletOne != null && inletTwo != null && inletOne.CurrentPipeDirection.ToDirection() == inletTwo.CurrentPipeDirection.ToDirection().GetClockwise90Degrees();
        }
    }
}
