using System;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Configs;
using Robust.Benchmarks.Configs;

namespace Content.Benchmarks
{
    internal static class Program
    {

        public static void Main(string[] args)
        {
            // KS14 Start: long planet soak runs, reported as tables instead of run through BenchmarkDotNet
            if (args.Length > 0 && args[0] == "ks-planet-soak")
            {
                _KS14.Planet.KsPlanetSoak.Run(args[1..]).GetAwaiter().GetResult();
                return;
            }

            // Likewise a busy round on the server
            if (args.Length > 0 && args[0] == "ks-round")
            {
                _KS14.Round.KsRoundBenchmark.Run(args[1..]).GetAwaiter().GetResult();
                return;
            }
            // The navmesh rebuild and path searches on their own
            if (args.Length > 0 && args[0] == "ks-pathfinding")
            {
                _KS14.NPC.KsPathfindingBenchmark.Run(args[1..]).GetAwaiter().GetResult();
                return;
            }
            // KS14 End

#if DEBUG
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("\nWARNING: YOU ARE RUNNING A DEBUG BUILD, USE A RELEASE BUILD FOR AN ACCURATE BENCHMARK");
            Console.WriteLine("THE DEBUG BUILD IS ONLY GOOD FOR FIXING A CRASHING BENCHMARK\n");
            var baseConfig = new DebugInProcessConfig();
#else
            var baseConfig = Environment.GetEnvironmentVariable("ROBUST_BENCHMARKS_ENABLE_SQL") != null
                ? DefaultSQLConfig.Instance
                : DefaultConfig.Instance;
#endif
            var config = ManualConfig.Create(baseConfig);
            config.BuildTimeout = TimeSpan.FromMinutes(5);
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
        }
    }
}
