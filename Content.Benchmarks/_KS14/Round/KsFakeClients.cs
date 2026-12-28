#nullable enable
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Channels;
using System.Threading.Tasks;
using Robust.Server.Player;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.UnitTesting;

namespace Content.Benchmarks._KS14.Round;

/// <summary>
///     Players that exist only as the far end of a network channel. The engine's dummy sessions have their PVS states
///         computed and thrown away; these are sessions like any other, so states are serialised, compressed and handed
///         to the (in-memory) network, where their size is counted and they are dropped.
/// </summary>
public sealed class KsFakeClients
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    /// <summary>How many ticks behind a client's acknowledgement of a state is: about 100 ms of ping.</summary>
    private const uint AckDelay = 3;

    private readonly Channel<object> _received = Channel.CreateUnbounded<object>();
    private Action<ICommonSession, GameTick>? _ack;
    private PropertyInfo? _type, _length, _buffer;

    public ICommonSession[] Sessions = [];

    /// <summary>Totals over the states received since <see cref="Reset"/>.</summary>
    public long States, StateBytes, RawStateBytes, LeaveBytes, OtherBytes;

    public async Task Connect(RobustIntegrationTest.ServerIntegrationInstance server, int count)
    {
        var network = server.ResolveDependency<INetManager>();
        var writer = network.GetType().GetProperty("MessageChannelWriter", Any)!.GetValue(network)!;
        var serverWriter = (ChannelWriter<object>) writer;
        var connect = network.GetType().GetNestedType("ConnectMessage", BindingFlags.NonPublic)!;

        // The pool's own client may still be on the server. It never runs, so what is sent to it would only pile up.
        var players = server.ResolveDependency<IPlayerManager>();
        await server.WaitPost(() =>
        {
            foreach (var session in players.Sessions.ToArray())
            {
                session.Channel.Disconnect("benchmark");
            }
        });
        await server.WaitRunTicks(5);

        for (var i = 0; i < count; i++)
        {
            serverWriter.TryWrite(Activator.CreateInstance(connect, _received.Writer, i + 1000, $"ks_bench_{i}")!);
        }

        await server.WaitRunTicks(5);

        // A client becomes a player once it asks for the player list.
        var message = network.GetType().GetNestedType("DataMessage", BindingFlags.NonPublic)!;
        foreach (var uid in ReadAssignedUids())
        {
            serverWriter.TryWrite(Activator.CreateInstance(message, ArrayPool<byte>.Shared.Rent(1), 0, typeof(MsgPlayerListReq), uid)!);
        }

        await server.WaitRunTicks(30);
        Drain();

        Sessions = players.Sessions.Where(s => s.Name.StartsWith("ks_bench_")).OrderBy(s => s.Name, StringComparer.Ordinal).ToArray();
        if (Sessions.Length != count)
            throw new Exception($"{Sessions.Length} of {count} clients connected");

        var pvs = server.EntMan.EntitySysManager.GetEntitySystemTypes().Single(t => t.FullName == "Robust.Server.GameStates.PvsSystem");
        _ack = (Action<ICommonSession, GameTick>) Delegate.CreateDelegate(typeof(Action<ICommonSession, GameTick>),
            server.EntMan.EntitySysManager.GetEntitySystem(pvs), pvs.GetMethod("OnClientAck", Any)!);
    }

    private List<int> ReadAssignedUids()
    {
        var uids = new List<int>();
        while (_received.Reader.TryRead(out var received))
        {
            if (received.GetType().Name == "ConfirmConnectMessage")
                uids.Add((int) received.GetType().GetProperty("AssignedUid")!.GetValue(received)!);
        }

        return uids;
    }

    /// <summary>Acknowledges states, as clients would. Call on the server's thread, before a tick.</summary>
    public void Ack(GameTick current)
    {
        if (current.Value <= AckDelay)
            return;

        foreach (var session in Sessions)
        {
            _ack!(session, new GameTick(current.Value - AckDelay));
        }
    }

    /// <summary>Takes in everything the server has sent.</summary>
    public void Drain()
    {
        while (_received.Reader.TryRead(out var message))
        {
            if (_buffer == null)
            {
                if (message.GetType().Name != "DataMessage")
                    continue;

                _type = message.GetType().GetProperty("MessageType")!;
                _length = message.GetType().GetProperty("Length")!;
                _buffer = message.GetType().GetProperty("PooledNetBuffer")!;
            }

            if (message.GetType().Name != "DataMessage")
                continue;

            var type = (Type) _type!.GetValue(message)!;
            var length = (int) _length!.GetValue(message)!;
            var buffer = (byte[]) _buffer.GetValue(message)!;

            if (type == typeof(MsgState))
            {
                States++;
                StateBytes += length;
                RawStateBytes += ReadVariableInt32(buffer);
            }
            else if (type == typeof(MsgStateLeavePvs))
            {
                LeaveBytes += length;
            }
            else
            {
                OtherBytes += length;
            }

            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public void Reset() => States = StateBytes = RawStateBytes = LeaveBytes = OtherBytes = 0;

    /// <summary>The first field of a state message: its size before compression, zigzag encoded.</summary>
    private static int ReadVariableInt32(byte[] buffer)
    {
        uint value = 0;
        for (var i = 0; i < 5; i++)
        {
            value |= (uint) (buffer[i] & 0x7F) << (7 * i);
            if (buffer[i] < 0x80)
                break;
        }

        return (int) (value >> 1) ^ -(int) (value & 1);
    }
}
