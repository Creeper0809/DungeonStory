#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;

internal static class VisitorBasicQueryVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_VISITOR_BASIC_QUERY_QA") == "1";
    internal const string BasicBefore = "Audit.VisitorBasic.Before", BasicAfter = "Audit.VisitorBasic.After";
    internal const string QueueBefore = "Audit.VisitorQueue.Before", QueueAfter = "Audit.VisitorQueue.After";
    private static readonly ProfilerMarker[] Markers = { new(BasicBefore), new(BasicAfter), new(QueueBefore), new(QueueAfter) };
    private static double consumed;

    internal static JObject Controlled()
    {
        string lifetime = CharacterAiPriorityCornerCaseDebugScenarios.RunWorkerAllocationLifetimeForArchitectureBatch();
        Require(lifetime.StartsWith("worker-allocation=PASS", StringComparison.Ordinal), "Worker allocation regression failed.");
        return new JObject { ["status"] = "PASS_VISITOR_BASIC_CONTROLLED", ["worker_allocation"] = lifetime };
    }

    internal static JObject Actual(IReadOnlyList<CharacterActor> actors)
    {
        Require(actors.Count >= 2, "Visitor queries require two actual actors.");
        int cases = 0;
        foreach (var actor in actors.Take(8))
        {
            var visitor = actor.BuildingVisitor; var snapshot = visitor.VisitorSnapshot;
            Require(visitor.IsRuntimeActive == snapshot.IsRuntimeActive && visitor.CanMove == snapshot.CanMove
                && visitor.Position == snapshot.Position, "Actual visitor basic values changed.");
            Require(Bits(OldPatience(visitor)) == Bits(BuildableObject.CalculateQueuePatienceMultiplier(visitor)), "Queue patience changed."); cases++;
        }
        var first = actors[0].BuildingVisitor; var timing = new JArray();
        for (int group = 0; group < 2; group++)
        {
            for (int warm = 0; warm < 4; warm++) { Read(first, group, true); Read(first, group, false); }
            for (int pair = 0; pair < 16; pair++) for (int turn = 0; turn < 2; turn++)
            {
                bool before = (turn == 0) == ((pair & 1) == 0); int gc = GC.CollectionCount(0); long start = Stopwatch.GetTimestamp();
                for (int call = 0; call < 2; call++) Read(first, group, before);
                timing.Add(new JObject { ["group"] = group == 0 ? "basic" : "queue", ["pair"] = pair,
                    ["variant"] = before ? "before" : "after", ["ms_two_calls"] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency,
                    ["gen0"] = GC.CollectionCount(0) - gc });
            }
        }
        return new JObject { ["status"] = "PASS_ACTUAL_VISITOR_BASIC_QUERIES", ["actor_comparisons"] = cases,
            ["basic_and_queue_values_equal"] = true, ["timing"] = timing };
    }

    internal static Action CreateRawProbe(CharacterActor actor)
    {
        var visitor = actor.BuildingVisitor; bool reverse = false;
        return () =>
        {
            for (int group = 0; group < 2; group++)
            {
                Read(visitor, group, true); Read(visitor, group, false);
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            }
            reverse = !reverse;
        };
        void Run(int group, bool before)
        { using (Markers[group * 2 + (before ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++) Read(visitor, group, before); }
    }

    private static void Read(IBuildingVisitorPort visitor, int group, bool before)
    {
        if (group == 1) { consumed += before ? OldPatience(visitor) : BuildableObject.CalculateQueuePatienceMultiplier(visitor); return; }
        consumed += (before ? visitor.VisitorSnapshot.IsRuntimeActive : visitor.IsRuntimeActive) ? 1d : 0d;
        consumed += (before ? visitor.VisitorSnapshot.CanMove : visitor.CanMove) ? 1d : 0d;
        Vector3 position = before ? visitor.VisitorSnapshot.Position : visitor.Position;
        consumed += position.x + position.y + position.z;
    }
    private static float OldPatience(IBuildingVisitorPort visitor) => Mathf.Max(0.25f,
        visitor.VisitorSnapshot.PersonalityPatience * visitor.VisitorSnapshot.ModelPatience);
    private static int Bits(float value) => BitConverter.SingleToInt32Bits(value);
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
#endif
