using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.Modules.Base;
using Content.Server._KS14.Packet.Modules.Network;
using Content.Server._KS14.Packet.Scripting;

namespace Content.Server._KS14.Packet;

/// <summary>
/// Handles <see cref="PacketNetworkComponent"/> logic - Getting receivers, randomizing frequencies, etc.
/// </summary>
public sealed partial class PacketSystem
{
    /// <summary>
    /// Stores all packet receivers.
    /// String value is address.
    /// </summary>
    private Dictionary<string, PacketNetwork> _networks = new();

    /// <summary>
    /// Tries to create network.
    /// Returns "NULL" if there's no addresses.
    /// </summary>
    /// <param name="addresses"></param>
    /// <param name="frequency"></param>
    /// <returns></returns>
    public string CreateNetwork(string[] addresses, int frequency)
    {
        var networkAddress = GenerateAddress();
        var entAddresses = new List<string>();

        foreach (var address in addresses)
        {
            if (!TryGetReceiver(frequency, address, out var receiver))
                continue;

            if (receiver.Comp.AddressNetwork != null)
                continue;

            receiver.Comp.AddressNetwork = networkAddress;
            entAddresses.Add(receiver.Comp.Address);
        }

        if (entAddresses.Count == 0)
            return "NULL";

        _networks.Add(networkAddress, new PacketNetwork(frequency, entAddresses.ToArray()));

        return networkAddress;
    }

    public bool TryGetNetwork(string address, [NotNullWhen(returnValue: true)] out PacketNetwork? network)
    {
        return _networks.TryGetValue(address, out network);
    }

    #region Data

    /// <summary>
    /// Keeps data for the receiver's scripts to take with <see cref="ReceiveDataMethod"/>.
    /// </summary>
    /// <param name="data">Of a script, only a copy made with <see cref="ScriptData"/>.</param>
    public void SendData(object? data, Entity<PacketExecutorComponent?> receiver)
    {
        if (!Resolve(receiver.Owner, ref receiver.Comp)
            || !TryGetMethods((receiver.Owner, receiver.Comp), "NetworkPacketModule", out var methods)
            || !TryFindMethod(methods, typeof(ReceiveDataMethod), out var method))
            return;

        if (!((ReceiveDataMethod)method).TryAdd(data, receiver.Comp.MaxWaitingData, receiver.Comp.MaxWaitingDataSize))
            AddLog(receiver.Comp, Loc.GetString("executor-log-data-lost"), once: true);
    }

    #endregion
}
