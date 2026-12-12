#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.LowLevel;

namespace DungeonStory.World.Presentation
{
    // Optional Release Player diagnostic. Collect on the main thread and write after the measured interval.
    internal sealed class GridFrameSpikeTrace
    {
        private readonly List<string> phases = new List<string> { "BetweenPlayerLoopPhases" };
        private readonly PlayerLoopSystem original = PlayerLoop.GetCurrentPlayerLoop();
        private readonly long[] phaseTicks, followingLoopTicks;
        private readonly FrameTiming[] latest = new FrameTiming[8];
        private readonly List<FrameTiming> native = new List<FrameTiming>(262144);
        private readonly HashSet<ulong> nativeStarts = new HashSet<ulong>(262144);
        private readonly List<Anchor> anchors = new List<Anchor>(262144);
        private readonly long qpcFrequency;
        private readonly List<Spike> spikes = new List<Spike>(1024);
        private readonly List<FrameInterval> intervals = new List<FrameInterval>(262144);
        private readonly int batchPhase, updatePhase, latePhase, finishRenderPhase, sendCompletePhase;
        private struct FrameInterval
        {
            internal int Frame, AnchorIndex, Collections;
            internal long Start, End, WorkStepDelta, CameraSubmit, Batch, Update, Late, FinishRender, SendComplete, Between, Other;
            internal double Tick, Boundary, View, Overlay;
        }
        private readonly ulong frequency = FrameTimingManager.GetCpuTimerFrequency();
        private readonly bool captureNative = FrameTimingManager.IsFeatureEnabled();
        private long phaseStart;
        private int current, lastGc;
        private bool active, followingLoop;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        [DllImport("kernel32.dll")] private static extern bool QueryPerformanceCounter(out long ticks);
        [DllImport("kernel32.dll")] private static extern bool QueryPerformanceFrequency(out long frequency);
#endif
        private struct Anchor
        {
            internal int Frame;
            internal long Boundary, Qpc, BeforeRead, AfterRead;
        }

        // Optional Windows QA plugin samples DXGI on Unity's rendering thread.
        [StructLayout(LayoutKind.Sequential)]
        private struct PresentStats
        {
            public long sampleQpc, syncQpc;
            public uint present, refresh, syncRefresh, submitted, interval;
            public int hr, fullscreen;
        }
        [DllImport("GridPresentStats", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr GetRenderEvent();
        [DllImport("GridPresentStats", CallingConvention = CallingConvention.Cdecl)]
        private static extern int ReadStats(out PresentStats stats);
        private readonly IntPtr presentEvent;
        private readonly List<PresentStats> display = new List<PresentStats>();
        private struct Spike
        {
            public long Start, End, FirstTicks, SecondTicks, FirstFollowingTicks, SecondFollowingTicks;
            public int Frame, First, Second, Collections, AnchorIndex;
            public double Tick, Boundary, View, Overlay;
        }

        public GridFrameSpikeTrace()
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (QueryPerformanceFrequency(out long qpcHz)) qpcFrequency = qpcHz;
#endif
            if (Array.IndexOf(System.Environment.GetCommandLineArgs(), "-gridDisplayTrace") >= 0)
            {
                presentEvent = GetRenderEvent();
                if (presentEvent == IntPtr.Zero) throw new InvalidOperationException("DXGI sampler unavailable.");
            }
            var loop = original;
            var groups = (PlayerLoopSystem[])loop.subSystemList.Clone();
            bool firstMarker = true;
            for (int g = 0; g < groups.Length; g++)
            {
                var children = groups[g].subSystemList;
                if (children == null) continue;
                var wrapped = new List<PlayerLoopSystem>(children.Length * 2 + 1);
                foreach (var child in children)
                {
                    int id = phases.Count;
                    phases.Add(groups[g].type?.Name + "." + child.type?.Name);
                    wrapped.Add(Marker(id, firstMarker));
                    firstMarker = false;
                    wrapped.Add(child);
                }
                wrapped.Add(Marker(0));
                groups[g].subSystemList = wrapped.ToArray();
            }
            batchPhase = phases.IndexOf("PostLateUpdate.BatchModeUpdate");
            updatePhase = phases.IndexOf("Update.ScriptRunBehaviourUpdate");
            latePhase = phases.IndexOf("PreLateUpdate.ScriptRunBehaviourLateUpdate");
            finishRenderPhase = phases.IndexOf("PostLateUpdate.FinishFrameRendering");
            sendCompletePhase = phases.IndexOf("PostLateUpdate.PlayerSendFrameComplete");
            phaseTicks = new long[phases.Count];
            followingLoopTicks = new long[phases.Count];
            loop.subSystemList = groups;
            PlayerLoop.SetPlayerLoop(loop);
        }

        private PlayerLoopSystem Marker(int id, bool beginsLoop = false) => new PlayerLoopSystem {
            type = typeof(GridFrameSpikeTrace), updateDelegate = () => {
                if (active)
                {
                    RecordPhase(Stopwatch.GetTimestamp());
                    if (beginsLoop) followingLoop = true;
                }
                current = id;
            }
        };

        private void RecordPhase(long end)
        {
            long elapsed = end - phaseStart;
            phaseTicks[current] += elapsed;
            if (followingLoop) followingLoopTicks[current] += elapsed;
            phaseStart = end;
        }

        private void CaptureAnchor(long boundary)
        {
            var anchor = new Anchor { Frame = Time.frameCount, Boundary = boundary };
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            anchor.BeforeRead = Stopwatch.GetTimestamp();
            if (!QueryPerformanceCounter(out anchor.Qpc)) anchor.Qpc = 0;
            anchor.AfterRead = Stopwatch.GetTimestamp();
#endif
            anchors.Add(anchor);
        }

        // QPC is sampled inside the observer, after the Update boundary. Keep the raw
        // samples for diagnostics, but align native starts with the actual boundary.
        private long BoundaryQpc(in Anchor anchor)
        {
            if (anchor.Qpc <= 0 || qpcFrequency <= 0 || anchor.AfterRead < anchor.BeforeRead) return 0;
            long midpoint = anchor.BeforeRead + (anchor.AfterRead - anchor.BeforeRead) / 2;
            return anchor.Qpc - (long)Math.Round((midpoint - anchor.Boundary) *
                (double)qpcFrequency / Stopwatch.Frequency);
        }

        public void Begin(long now)
        {
            spikes.Clear(); intervals.Clear(); native.Clear(); nativeStarts.Clear(); anchors.Clear(); display.Clear();
            CaptureAnchor(now);
            lastGc = GC.CollectionCount(0);
            Array.Clear(phaseTicks, 0, phaseTicks.Length);
            Array.Clear(followingLoopTicks, 0, followingLoopTicks.Length);
            followingLoop = false;
            active = true; phaseStart = now;
        }

        public void Record(long start, long end, double tick, double boundary, double view, double overlay,
            long workStepDelta, long cameraSubmitTicks)
        {
            CaptureAnchor(end);
            RecordPhase(end);
            int gc = GC.CollectionCount(0);
            long batch = PhaseTicks(batchPhase), update = PhaseTicks(updatePhase), late = PhaseTicks(latePhase);
            long finishRender = PhaseTicks(finishRenderPhase), sendComplete = PhaseTicks(sendCompletePhase);
            long total = end - start;
            intervals.Add(new FrameInterval { Frame = Time.frameCount - 1, AnchorIndex = anchors.Count - 2,
                Start = start, End = end, WorkStepDelta = workStepDelta, CameraSubmit = cameraSubmitTicks,
                Batch = batch, Update = update, Late = late, FinishRender = finishRender, SendComplete = sendComplete,
                Between = phaseTicks[0], Other = total - phaseTicks[0] - Math.Max(0, batch) - Math.Max(0, update)
                    - Math.Max(0, late) - Math.Max(0, finishRender) - Math.Max(0, sendComplete),
                Tick = tick, Boundary = boundary, View = view, Overlay = overlay, Collections = gc - lastGc });
            if ((end - start) * 1000.0 / Stopwatch.Frequency >= 1.5)
            {
                int first = -1, second = -1;
                for (int i = 0; i < phaseTicks.Length; i++)
                {
                    if (first < 0 || phaseTicks[i] > phaseTicks[first]) { second = first; first = i; }
                    else if (second < 0 || phaseTicks[i] > phaseTicks[second]) second = i;
                }
                spikes.Add(new Spike { Frame = Time.frameCount - 1, Start = start, End = end, First = first,
                    Second = second, FirstTicks = phaseTicks[first], SecondTicks = phaseTicks[second],
                    FirstFollowingTicks = followingLoopTicks[first], SecondFollowingTicks = followingLoopTicks[second],
                    AnchorIndex = anchors.Count - 2,
                    Tick = tick, Boundary = boundary, View = view, Overlay = overlay, Collections = gc - lastGc });
            }
            lastGc = gc;
            Array.Clear(phaseTicks, 0, phaseTicks.Length);
            Array.Clear(followingLoopTicks, 0, followingLoopTicks.Length);
            followingLoop = false;
            if (presentEvent != IntPtr.Zero)
            {
                GL.IssuePluginEvent(presentEvent, 1);
                if (ReadStats(out var snapshot) != 0 && (display.Count == 0 || display[display.Count - 1].sampleQpc != snapshot.sampleQpc))
                    display.Add(snapshot);
            }
            if (!captureNative) return;
            FrameTimingManager.CaptureFrameTimings();
            uint count = FrameTimingManager.GetLatestTimings((uint)latest.Length, latest);
            for (int i = 0; i < count; i++)
                if (latest[i].frameStartTimestamp != 0 && nativeStarts.Add(latest[i].frameStartTimestamp))
                    native.Add(latest[i]);
        }

        private long PhaseTicks(int phase) => phase < 0 ? -1 : phaseTicks[phase];
        private static double PhaseMilliseconds(long ticks, double factor) => ticks < 0 ? -1 : ticks * factor;

        public void Write(string trial)
        {
            active = false;
            string root = Path.GetDirectoryName(Application.consoleLogPath);
            double ms = 1000.0 / Stopwatch.Frequency;
            native.Sort((left, right) => left.frameStartTimestamp.CompareTo(right.frameStartTimestamp));
            WriteAlignment(root, trial, ms);
            // Lightweight all-frame data. Detailed subsystem snapshots keep their existing selection rules.
            using (var writer = File.CreateText(Path.Combine(root, $"frame-intervals-{trial}.csv")))
            {
                writer.WriteLine("unityFrame,workStepDelta,frameMs,cameraSubmitMs,batchModeUpdateMs,scriptUpdateMs,scriptLateUpdateMs,finishFrameRenderingMs,playerSendFrameCompleteMs,betweenLoopPhasesMs,otherLoopPhasesMs,gridTickMs,boundaryMs,gridViewMs,overlayMs,gcCollections,startUpdateRawQpc,endUpdateRawQpc");
                foreach (var f in intervals)
                {
                    var from = anchors[f.AnchorIndex];
                    var to = anchors[f.AnchorIndex + 1];
                    writer.WriteLine(FormattableString.Invariant($"{f.Frame},{f.WorkStepDelta},{(f.End-f.Start)*ms:R},{f.CameraSubmit*ms:R},{PhaseMilliseconds(f.Batch,ms):R},{PhaseMilliseconds(f.Update,ms):R},{PhaseMilliseconds(f.Late,ms):R},{PhaseMilliseconds(f.FinishRender,ms):R},{PhaseMilliseconds(f.SendComplete,ms):R},{f.Between*ms:R},{f.Other*ms:R},{f.Tick:R},{f.Boundary:R},{f.View:R},{f.Overlay:R},{f.Collections},{from.Qpc},{to.Qpc}"));
                }
            }
            using (var writer = File.CreateText(Path.Combine(root, $"spikes-{trial}.csv")))
            {
                writer.WriteLine("frame,startQpcSeconds,endQpcSeconds,frameMs,firstPhase,firstMs,secondPhase,secondMs,gridTickMs,boundaryMs,gridViewMs,overlayMs,gcCollections");
                foreach (var s in spikes)
                    writer.WriteLine(FormattableString.Invariant($"{s.Frame},{s.Start/(double)Stopwatch.Frequency:R},{s.End/(double)Stopwatch.Frequency:R},{(s.End-s.Start)*ms:R},{phases[s.First]},{s.FirstTicks*ms:R},{phases[s.Second]},{s.SecondTicks*ms:R},{s.Tick:R},{s.Boundary:R},{s.View:R},{s.Overlay:R},{s.Collections}"));
            }
            if (presentEvent != IntPtr.Zero)
            {
                using var writer = File.CreateText(Path.Combine(root, $"display-{trial}.csv"));
                writer.WriteLine("sampleQpc,syncQpc,present,refresh,syncRefresh,submitted,interval,hr,fullscreen");
                foreach (var d in display)
                    writer.WriteLine($"{d.sampleQpc},{d.syncQpc},{d.present},{d.refresh},{d.syncRefresh},{d.submitted},{d.interval},{d.hr},{d.fullscreen}");
            }
            using var stream = new BinaryWriter(File.Create(Path.Combine(root, $"native-timings-{trial}.bin")));
            stream.Write(frequency);
            foreach (var timing in native)
            {
                stream.Write(timing.frameStartTimestamp); stream.Write(timing.cpuFrameTime);
                stream.Write(timing.cpuMainThreadFrameTime); stream.Write(timing.cpuMainThreadPresentWaitTime);
                stream.Write(timing.cpuRenderThreadFrameTime); stream.Write(timing.gpuFrameTime);
            }
        }

        private void WriteAlignment(string root, string trial, double ms)
        {
            using (var stream = new BinaryWriter(File.Create(Path.Combine(root, $"update-anchors-{trial}.bin"))))
            {
                stream.Write(Stopwatch.Frequency); stream.Write(qpcFrequency);
                foreach (var a in anchors)
                {
                    stream.Write(a.Frame); stream.Write(a.Boundary); stream.Write(a.Qpc);
                    stream.Write(a.BeforeRead); stream.Write(a.AfterRead);
                }
            }
            using (var stream = new BinaryWriter(File.Create(Path.Combine(root, $"native-frame-details-{trial}.bin"))))
            {
                stream.Write(frequency);
                foreach (var t in native)
                {
                    stream.Write(t.frameStartTimestamp); stream.Write(t.firstSubmitTimestamp);
                    stream.Write(t.cpuTimePresentCalled); stream.Write(t.cpuTimeFrameComplete);
                    stream.Write(t.cpuFrameTime); stream.Write(t.cpuMainThreadFrameTime);
                    stream.Write(t.cpuMainThreadPresentWaitTime); stream.Write(t.cpuRenderThreadFrameTime);
                    stream.Write(t.gpuFrameTime);
                }
            }
            using var writer = File.CreateText(Path.Combine(root, $"spike-alignment-{trial}.csv"));
            writer.WriteLine("startUnityFrame,endUnityFrame,startUpdateRawQpc,endUpdateRawQpc,startNativeStatus,startNativeFrameStart,endNativeStatus,endNativeFrameStart,firstPhase,firstBeforeNextLoopMs,firstInNextLoopMs,secondPhase,secondBeforeNextLoopMs,secondInNextLoopMs");
            foreach (var s in spikes)
            {
                var from = anchors[s.AnchorIndex];
                var to = anchors[s.AnchorIndex + 1];
                string fromStatus = MatchNativeStart(s.AnchorIndex, out ulong fromNative);
                string toStatus = MatchNativeStart(s.AnchorIndex + 1, out ulong toNative);
                writer.WriteLine(FormattableString.Invariant($"{from.Frame},{to.Frame},{from.Qpc},{to.Qpc},{fromStatus},{fromNative},{toStatus},{toNative},{phases[s.First]},{(s.FirstTicks - s.FirstFollowingTicks) * ms:R},{s.FirstFollowingTicks * ms:R},{phases[s.Second]},{(s.SecondTicks - s.SecondFollowingTicks) * ms:R},{s.SecondFollowingTicks * ms:R}"));
            }
        }

        // A native frame starts after the previous Update and no later than this Update.
        // A spike spans two Updates, so each end is matched to its own engine frame.
        private string MatchNativeStart(int anchorIndex, out ulong timestamp)
        {
            timestamp = 0;
            if (!captureNative || frequency == 0) return "native-disabled";
            if (native.Count == 0) return "no-native-samples";
            if (anchorIndex == 0) return "no-prior-update";
            var previous = anchors[anchorIndex - 1];
            var currentAnchor = anchors[anchorIndex];
            long previousBoundary = BoundaryQpc(previous), currentBoundary = BoundaryQpc(currentAnchor);
            if (previous.Frame + 1 != currentAnchor.Frame) return "nonadjacent-updates";
            if (qpcFrequency <= 0 || (ulong)qpcFrequency != frequency || previousBoundary <= 0 || currentBoundary <= previousBoundary)
                return "clock-unavailable";
            int low = 0, high = native.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (native[mid].frameStartTimestamp <= (ulong)previousBoundary) low = mid + 1;
                else high = mid;
            }
            if (low == native.Count || native[low].frameStartTimestamp > (ulong)currentBoundary) return "missing-native-start";
            if (low + 1 < native.Count && native[low + 1].frameStartTimestamp <= (ulong)currentBoundary) return "multiple-native-starts";
            timestamp = native[low].frameStartTimestamp;
            return "matched";
        }
        public void RestoreLoop() => PlayerLoop.SetPlayerLoop(original);
    }
}
#endif
