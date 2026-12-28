#nullable enable
using System;
using System.Reflection;
using Robust.Server;
using Robust.Server.GameStates;
using Robust.Shared.Analyzers;
using Robust.UnitTesting;

namespace Content.Benchmarks._KS14.Round;

/// <summary>Stands between the server loop and the game state manager, to count what building states allocates.</summary>
[Virtual] // DispatchProxy derives from it.
public class KsStateProxy : DispatchProxy
{
    private IServerGameStateManager _inner = default!;
    private Action<long> _allocated = default!;

    internal static void Install(RobustIntegrationTest.ServerIntegrationInstance server, KsRoundBenchmark.Probe probe)
    {
        var baseServer = server.ResolveDependency<IBaseServer>();
        var field = baseServer.GetType().GetField("_stateManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var proxy = Create<IServerGameStateManager, KsStateProxy>();
        var self = (KsStateProxy) (object) proxy;
        self._inner = (IServerGameStateManager) field.GetValue(baseServer)!;
        self._allocated = bytes =>
        {
            if (probe.Running)
                probe.StateAllocated += bytes;
        };
        field.SetValue(baseServer, proxy);
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name != nameof(IServerGameStateManager.SendGameStateUpdate))
            return method.Invoke(_inner, args);

        var before = GC.GetTotalAllocatedBytes(precise: true);
        _inner.SendGameStateUpdate();
        _allocated(GC.GetTotalAllocatedBytes(precise: true) - before);
        return null;
    }
}
