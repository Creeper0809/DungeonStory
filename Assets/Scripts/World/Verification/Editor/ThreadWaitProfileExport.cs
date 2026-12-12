using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // Offline QA only. Reads a bounded native profile; never starts a scene or modifies game state.
    internal static class ThreadWaitProfileExport
    {
        private sealed class Total
        {
            internal long Count;
            internal double Sum, Max, SelfSum, SelfMax;
        }

        public static void RunForBatch()
        {
            string[] inputs = (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_THREAD_WAIT_PROFILE") ?? "").Split('|');
            if (inputs.Length < 1 || inputs.Length > 2) throw new InvalidOperationException("Select one or two bounded native profiles.");
            foreach (string input in inputs) Export(input);
        }

        private static void Export(string selectedInput)
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "../Artifacts/QA")) + Path.DirectorySeparatorChar;
            string input = Path.GetFullPath(selectedInput);
            // The external 512MiB guard polls once per second; permit its final buffered flush.
            if (!input.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(input) || new FileInfo(input).Length > 768L * 1024 * 1024)
                throw new InvalidOperationException("Expected a bounded native profile under Artifacts/QA (768MiB including final flush).");
            if (!ProfilerDriver.LoadProfile(input, false)) throw new InvalidOperationException("Native profile could not be loaded.");
            string output = Path.Combine(Path.GetDirectoryName(input), Path.GetFileNameWithoutExtension(input) + "-export");
            Directory.CreateDirectory(output);
            var totals = new Dictionary<string, Total>();
            var candidates = new List<(int Frame, double Wait)>();
            var slowFrames = new List<int>();
            int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
            int from = Math.Max(first, last - 2999);
            using (var frames = new StreamWriter(Path.Combine(output, "native-frames.csv")))
            {
                frames.WriteLine("frame,thread,threadId,startMs,durationMs,samples,presentWaitMs,finishRenderingMs,scriptUpdateMs");
                for (int frame = from; frame <= last; frame++)
                    for (int thread = 0; ; thread++)
                    {
                        using var view = ProfilerDriver.GetRawFrameDataView(frame, thread);
                        if (!view.valid) break;
                        double wait = 0, finish = 0, script = 0;
                        string label = view.threadGroupName + "/" + view.threadName;
                        var own = new double[view.sampleCount];
                        var ancestry = new Stack<(int Index, int End)>();
                        for (int sample = 0; sample < view.sampleCount; sample++)
                        {
                            while (ancestry.Count > 0 && sample > ancestry.Peek().End) ancestry.Pop();
                            double duration = view.GetSampleTimeMs(sample);
                            own[sample] += duration;
                            if (ancestry.Count > 0) own[ancestry.Peek().Index] -= duration;
                            int descendants = view.GetSampleChildrenCountRecursive(sample);
                            if (descendants > 0) ancestry.Push((sample, sample + descendants));
                        }
                        for (int sample = 0; sample < view.sampleCount; sample++)
                        {
                            string name = view.GetSampleName(sample) ?? "<unnamed marker " + view.GetSampleMarkerId(sample) + ">";
                            double ms = view.GetSampleTimeMs(sample);
                            if (name.EndsWith("WaitForLastPresentationAndUpdateTime", StringComparison.Ordinal)) wait += ms;
                            if (name.EndsWith("FinishFrameRendering", StringComparison.Ordinal)) finish += ms;
                            if (name.EndsWith("ScriptRunBehaviourUpdate", StringComparison.Ordinal)) script += ms;
                            // Tiny per-actor samples can dominate in aggregate. Keep every
                            // sample in totals; only the detailed timeline is size-filtered.
                            string key = label + "\t" + name;
                            if (!totals.TryGetValue(key, out var total)) totals.Add(key, total = new Total());
                            total.Count++; total.Sum += ms; total.Max = Math.Max(total.Max, ms);
                            double self = Math.Max(0, own[sample]);
                            total.SelfSum += self; total.SelfMax = Math.Max(total.SelfMax, self);
                        }
                        frames.WriteLine(FormattableString.Invariant($"{frame},{Csv(label)},{view.threadId},{view.frameStartTimeMs:R},{view.frameTimeMs:R},{view.sampleCount},{wait:R},{finish:R},{script:R}"));
                        if (thread == 0)
                        {
                            candidates.Add((frame, wait));
                            if (view.frameTimeMs > 20) slowFrames.Add(frame);
                        }
                    }
            }
            candidates.Sort((a, b) => b.Wait.CompareTo(a.Wait));
            var selected = new SortedSet<int>();
            foreach (int frame in slowFrames) selected.Add(frame);
            for (int i = 0; i < Math.Min(40, candidates.Count); i++)
                for (int offset = -2; offset <= 1; offset++)
                    if (candidates[i].Frame + offset >= first && candidates[i].Frame + offset <= last) selected.Add(candidates[i].Frame + offset);
            using (var samples = new StreamWriter(Path.Combine(output, "native-samples.csv")))
            {
                samples.WriteLine("frame,thread,threadId,sample,parent,name,startMs,durationMs");
                foreach (int frame in selected)
                    for (int thread = 0; ; thread++)
                    {
                        using var view = ProfilerDriver.GetRawFrameDataView(frame, thread);
                        if (!view.valid) break;
                        var parents = new Stack<(int Index, int End)>();
                        for (int sample = 0; sample < view.sampleCount; sample++)
                        {
                            while (parents.Count > 0 && sample > parents.Peek().End) parents.Pop();
                            int parent = parents.Count == 0 ? -1 : parents.Peek().Index;
                            double ms = view.GetSampleTimeMs(sample);
                            if (ms >= .01)
                                samples.WriteLine(FormattableString.Invariant($"{frame},{Csv(view.threadGroupName + "/" + view.threadName)},{view.threadId},{sample},{parent},{Csv(view.GetSampleName(sample))},{view.GetSampleStartTimeMs(sample):R},{ms:R}"));
                            int children = view.GetSampleChildrenCountRecursive(sample);
                            if (children > 0) parents.Push((sample, sample + children));
                        }
                    }
            }
            using (var markers = new StreamWriter(Path.Combine(output, "native-markers.csv")))
            {
                markers.WriteLine("thread,name,count,inclusiveTotalMs,maxMs,selfTotalMs,maxSelfMs");
                foreach (var entry in totals)
                {
                    string[] parts = entry.Key.Split('\t');
                    markers.WriteLine(FormattableString.Invariant($"{Csv(parts[0])},{Csv(parts[1])},{entry.Value.Count},{entry.Value.Sum:R},{entry.Value.Max:R},{entry.Value.SelfSum:R},{entry.Value.SelfMax:R}"));
                }
            }
            File.WriteAllText(Path.Combine(output, "native-export.txt"), $"PASS\nloadedFrames={first}..{last}\nanalyzedFrames={from}..{last}\ntimelineFrames={selected.Count}\ninclusiveTimesOverlap=true\ndevelopmentDiagnosticOnly=true\n");
            Debug.Log("Thread wait native profile export complete: " + output);
        }

        private static string Csv(string text) => "\"" + (text ?? "<unnamed>").Replace("\"", "\"\"") + "\"";
    }
}
