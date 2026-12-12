using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;

namespace DungeonStory.World.Editor
{
    // Public-contract component probe. Its Editor times are not a Player frame benchmark.
    internal static class NavigationLayoutProbe
    {
        [Serializable] private sealed class Result
        {
            public string caseName;
            public int gridCells, reachableCells, iterations;
            public long setupBytes, mapBytes, retainedBytes, expandedNodes, checksum;
            public double bytesPerMap;
            public double[] millisecondsPerMap;
        }
        [Serializable] private sealed class Report
        {
            public string scope = "Editor geometry-query component; allocation counter includes other threads; retained heap diagnostic outside timing; no gameplay/frame acceptance";
            public bool allocationCounterVerified;
            public Result[] cases;
        }

        internal static void Run(string output)
        {
            bool enabled = Profiler.enabled;
            bool memory = Profiler.GetAreaEnabled(ProfilerArea.Memory);
            bool cpu = Profiler.GetAreaEnabled(ProfilerArea.CPU);
            try
            {
                Profiler.enabled = true;
                Profiler.SetAreaEnabled(ProfilerArea.Memory, true);
                Profiler.SetAreaEnabled(ProfilerArea.CPU, true);
                using var counter = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
                long before = counter.CurrentValue;
                var positiveControl = new byte[8192];
                bool verified = counter.Valid && counter.CurrentValue - before >= positiveControl.Length;
                GC.KeepAlive(positiveControl);
                if (!verified) throw new InvalidOperationException("Navigation allocation counter positive control failed.");
                var report = new Report { allocationCounterVerified = verified, cases = new Result[3] };
                report.cases[0] = Measure("small-connected-room", 8, 1, counter);
                report.cases[1] = Measure("twelve-floors", 192, 12, counter);
                report.cases[2] = Measure("all-floors", 192, 144, counter);
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "navigation-layout-probe.json"), JsonUtility.ToJson(report, true));
                Debug.Log("NAVIGATION_LAYOUT_PROBE=PASS");
            }
            finally
            {
                Profiler.SetAreaEnabled(ProfilerArea.Memory, memory);
                Profiler.SetAreaEnabled(ProfilerArea.CPU, cpu);
                Profiler.enabled = enabled;
            }
        }

        private static Result Measure(string name, int connectedWidth, int connectedRows, ProfilerRecorder counter)
        {
            const int width = 192, height = 144, iterations = 32;
            var cells = new CellData[width * height];
            Array.Fill(cells, new CellData(TerrainKind.Ground, CellArea.Interior));
            var edges = new List<BoundaryEdit>();
            var links = new List<TraversalLink>();
            for (int y = 1; y < connectedRows; y++)
            {
                for (int x = 0; x < connectedWidth; x++)
                    edges.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                links.Add(new TraversalLink("floor-" + y, new CellCoord(0, y - 1), new CellCoord(0, y), TraversalKind.Stairs, 10));
            }
            if (connectedWidth < width)
                edges.Add(new BoundaryEdit(new BoundaryCoord(connectedWidth, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            long beforeSetup = counter.CurrentValue;
            var geometry = WorldGridSimulation.CreateGeometryQueries(width, height, cells, edges, links);
            long setupBytes = counter.CurrentValue - beforeSetup;
            var nav = geometry.Navigation;
            var walker = new TraversalPolicy(walkCost: 10);
            var start = new CellCoord(0, 0);
            var end = new CellCoord(connectedWidth - 1, connectedRows - 1);
            long expected = (connectedWidth - 1L + connectedRows - 1L) * 10;
            long checksum = 0;
            for (int i = 0; i < 8; i++) ReadMap();
            var retained = new NavigationRoutes[iterations];
            long heap = GC.GetTotalMemory(true);
            long nodes = nav.ExpandedNodes, bytes = counter.CurrentValue;
            for (int i = 0; i < iterations; i++) retained[i] = ReadMap();
            bytes = counter.CurrentValue - bytes;
            nodes = nav.ExpandedNodes - nodes;
            long retainedBytes = GC.GetTotalMemory(true) - heap;
            GC.KeepAlive(retained);
            if (nodes != (long)connectedWidth * connectedRows * iterations)
                throw new InvalidOperationException("Unexpected connected geometry in " + name);
            // Allocation and timing are separate phases, with normal GC retained in both.
            Profiler.enabled = false;
            var times = new double[5];
            for (int round = 0; round < times.Length; round++)
            {
                long begin = System.Diagnostics.Stopwatch.GetTimestamp();
                for (int i = 0; i < iterations; i++) ReadMap();
                times[round] = (System.Diagnostics.Stopwatch.GetTimestamp() - begin) * 1000.0 /
                    System.Diagnostics.Stopwatch.Frequency / iterations;
            }
            Profiler.enabled = true;
            return new Result { caseName = name, gridCells = cells.Length, reachableCells = connectedWidth * connectedRows,
                iterations = iterations, setupBytes = setupBytes, mapBytes = bytes, retainedBytes = retainedBytes, bytesPerMap = (double)bytes / iterations,
                expandedNodes = nodes, checksum = checksum, millisecondsPerMap = times };

            NavigationRoutes ReadMap()
            {
                var routes = nav.MapRoutes(start, walker, false);
                if (!routes.TryGetCost(end, out long cost) || cost != expected)
                    throw new InvalidOperationException("Unexpected directed route cost in " + name);
                checksum += cost;
                return routes;
            }
        }
    }
}
