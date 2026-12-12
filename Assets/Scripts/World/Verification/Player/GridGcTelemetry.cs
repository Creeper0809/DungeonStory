#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DungeonStory.World.Runtime;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace DungeonStory.World.Presentation
{
    // QA observer only: preserves gameplay GC settings and writes outside the measured window.
    internal sealed class GridGcTelemetry : IDisposable
    {
        [Serializable] internal sealed class Statistic
        {
            public long samples, total, nonzero, max, p50, p99;
            public double mean;
        }
        [Serializable] internal sealed class Section
        {
            public string name;
            public long samples, totalBytes, nonzero, maxBytes;
            internal Section(string name) => this.name = name;
            internal void Add(long bytes) { samples++; totalBytes += bytes; if (bytes > 0) nonzero++; maxBytes = Math.Max(maxBytes, bytes); }
        }
        [Serializable] internal sealed class CollectionMarker
        {
            public string name;
            public bool available, confirmedByPostRunCollection;
            public long observedFrames, invocations, totalNanoseconds, maxNanoseconds, postRunNanoseconds;
        }
        [Serializable] internal struct HeapPoint
        {
            public double seconds;
            public long usedBytes, reservedBytes;
            public int collections;
        }
        [Serializable] internal sealed class Summary
        {
            public int schemaVersion = 2;
            public string backend, definition = "Unity GC Allocated In Frame counter (all threads). Scope deltas are allocations during the synchronous scope, possibly including concurrent background allocations; not exact main-thread-only attribution. Benchmark observer/command-issuer reported separately. Scope/phase totals overlap. Collection markers are separate, possibly nested. Startup/post-run full GC diagnostics are excluded from frame/tick measurements.";
            public bool developmentBuild, incremental, allocatedByteCounterVerified, allThreadAllocationAvailable, profilerEnabled;
            public int speed, collectionCounterDelta;
            public double measuredSeconds, simulatedSeconds, frameBytesPerGameSecond;
            public Statistic frameAllocated, outsideBenchmarkUpdate, benchmarkUpdate, workFrameWorldTick;
            public Section[] sections;
            public CollectionMarker[] collectionMarkers;
            public HeapPoint[] heap;
            public long usedAtStart, reservedAtStart, usedAtEnd, reservedAtEnd, usedAfterPostRunCollection, reservedAfterPostRunCollection;
            public double postRunFullCollectionMs;
            public int postRunCollectionCounterDelta;
        }
        private struct Frame
        {
            internal int Id, WorkSteps, Collections;
            internal long Gross, Observer, Outside, World;
        }
        private sealed class Marker : IDisposable
        {
            internal readonly CollectionMarker Result;
            internal ProfilerRecorder Recorder;
            private int consumed;
            internal Marker(string name, ProfilerCategory category)
            {
                Result = new CollectionMarker { name = name };
                Recorder = ProfilerRecorder.StartNew(category, name, Capacity, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.SumAllSamplesInFrame);
                Result.available = Recorder.Valid;
            }
            internal void Sample()
            {
                if (!Recorder.Valid) return;
                int count = Recorder.Count;
                if (count < consumed || count == Capacity) throw new InvalidOperationException("GC marker sample capacity exceeded.");
                while (consumed < count)
                {
                    var sample = Recorder.GetSample(consumed++);
                    Result.totalNanoseconds += sample.Value;
                    Result.maxNanoseconds = Math.Max(Result.maxNanoseconds, sample.Value);
                    if (sample.Value > 0) { Result.observedFrames++; Result.invocations += sample.Count; }
                }
            }
            internal void Begin() { Recorder.Reset(); Recorder.Start(); consumed = 0; }
            internal long StopAndReadPending()
            {
                Recorder.Stop(); long total = 0;
                while (consumed < Recorder.Count) total += Recorder.GetSample(consumed++).Value;
                return total;
            }
            public void Dispose() => Recorder.Dispose();
        }
        private const int Capacity = 262144;
        private readonly List<Frame> frames = new(Capacity);
        private readonly List<HeapPoint> heap = new(384);
        private readonly long[] scratch = new long[Capacity];
        private readonly List<Marker> markers = new();
        private readonly ProfilerRecorder allocated;
        private readonly bool allocationProbe;
        private readonly bool profilerWasEnabled, cpuWasEnabled, memoryWasEnabled;
        private readonly string[] scopeNames = { "WorldTick (inclusive)", "BoundaryCommand", "GridView", "GasOverlay", "FacilityView", "CrewDrawing", "DefenseDrawing", "GroundDrawing", "SymbolUpload", "CharacterDrawing", "CharacterUpload", "CharacterComposition", "ShotEffects", "CrewPose", "CrewWorkerVisual", "CharacterInterpolate", "CharacterShadowEnd", "CharacterCarriedEnd", "CharacterWaterDetails", "CrewMemberLook", "CrewInteractionPose", "CrewDiningPlace", "CrewCookSurface", "CrewCargo",
            "GridLateUpdate (inclusive)", "ExplorationView", "Scenery", "CameraLighting" };
        private static readonly int[] scopeParts = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12,
            (int)GridFrameTelemetry.CpuPart.CrewPose, (int)GridFrameTelemetry.CpuPart.CrewWorkerVisual,
            (int)GridFrameTelemetry.CpuPart.CharacterInterpolate, (int)GridFrameTelemetry.CpuPart.CharacterShadowEnd,
            (int)GridFrameTelemetry.CpuPart.CharacterCarriedEnd, (int)GridFrameTelemetry.CpuPart.CharacterWaterDetails,
            (int)GridFrameTelemetry.CpuPart.CrewMemberLook, (int)GridFrameTelemetry.CpuPart.CrewInteractionPose, (int)GridFrameTelemetry.CpuPart.CrewDiningPlace, (int)GridFrameTelemetry.CpuPart.CrewCookSurface, (int)GridFrameTelemetry.CpuPart.CrewCargo,
            (int)GridFrameTelemetry.CpuPart.GridLateUpdate, (int)GridFrameTelemetry.CpuPart.ExplorationView,
            (int)GridFrameTelemetry.CpuPart.Scenery, (int)GridFrameTelemetry.CpuPart.CameraLighting };
        private readonly string[] phaseNames = { "environment", "facilities", "physiology", "dispatch", "emergencies", "construction", "residents", "reception", "shops", "defense", "captivity", "medicine",
            "exploration", "lightRefresh", "naturalSources", "facilitySources", "clock", "travel" };
        private Section[] sections;
        private Summary summary;
        private bool active;
        private long observerBytes, started;
        private int startCollections, previousCollections;
        private double nextHeapPoint;

        internal GridGcTelemetry()
        {
            profilerWasEnabled = Profiler.enabled;
            // Unity 6 captures a thumbnail every 15 frames by default, adding GPU readbacks.
            Profiler.SetScreenshotCaptureFrameInterval(0);
            cpuWasEnabled = Profiler.GetAreaEnabled(ProfilerArea.CPU);
            memoryWasEnabled = Profiler.GetAreaEnabled(ProfilerArea.Memory);
            Profiler.SetAreaEnabled(ProfilerArea.CPU, true); Profiler.SetAreaEnabled(ProfilerArea.Memory, true); Profiler.enabled = true;
            allocated = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            long before = ReadAllocated();
            var probe = new byte[8192];
            long delta = ReadAllocated() - before;
            allocationProbe = allocated.Valid && delta >= probe.Length;
            GC.KeepAlive(probe);
            var available = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(available);
            foreach (var handle in available)
            {
                var info = ProfilerRecorderHandle.GetDescription(handle);
                if (info.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds &&
                    (info.Name == "GC.Collect" || info.Name == "GarbageCollector.CollectIncremental"))
                    markers.Add(new Marker(info.Name, info.Category));
            }
            if (!markers.Exists(m => m.Result.name == "GC.Collect")) markers.Add(new Marker("GC.Collect", ProfilerCategory.Scripts));
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            if (GarbageCollector.isIncremental) GarbageCollector.CollectIncremental(1);
            var positive = new List<CollectionMarker>();
            foreach (var marker in markers)
            {
                marker.Result.postRunNanoseconds = marker.StopAndReadPending();
                marker.Result.confirmedByPostRunCollection = marker.Result.postRunNanoseconds > 0;
                positive.Add(marker.Result);
            }
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "gc-positive-controls.json"),
                JsonUtility.ToJson(new Summary { definition = "Startup positive controls only, before warmup. Allocates 8192B and performs two full collections.",
                    allocatedByteCounterVerified = allocationProbe, profilerEnabled = Profiler.enabled,
                    frameAllocated = new Statistic { total = delta }, collectionMarkers = positive.ToArray() }, true));
            if (!allocationProbe || !positive.Exists(m => m.confirmedByPostRunCollection))
                throw new InvalidOperationException("GC telemetry positive controls failed; see gc-positive-controls.json.");
        }

        internal long ReadAllocated() => allocated.Valid ? allocated.CurrentValue : 0;

        internal void Begin(int speed, long updateStartBytes)
        {
            frames.Clear(); heap.Clear();
            sections = new Section[scopeNames.Length + phaseNames.Length];
            for (int i = 0; i < sections.Length; i++) sections[i] = new Section(i < scopeNames.Length ? scopeNames[i] : phaseNames[i - scopeNames.Length]);
            summary = new Summary { speed = speed, developmentBuild = UnityEngine.Debug.isDebugBuild, incremental = GarbageCollector.isIncremental, profilerEnabled = Profiler.enabled,
#if ENABLE_MONO
                backend = "Mono",
#else
                backend = "IL2CPP",
#endif
                allocatedByteCounterVerified = allocationProbe, allThreadAllocationAvailable = allocated.Valid,
                usedAtStart = Profiler.GetMonoUsedSizeLong(), reservedAtStart = Profiler.GetMonoHeapSizeLong() };
            foreach (var marker in markers)
            {
                marker.Begin();
                var r = marker.Result; r.observedFrames = r.invocations = r.totalNanoseconds = r.maxNanoseconds = r.postRunNanoseconds = 0;
                r.confirmedByPostRunCollection = false;
            }
            startCollections = previousCollections = GC.CollectionCount(0);
            started = Stopwatch.GetTimestamp(); nextHeapPoint = 0;
            observerBytes = 0; active = true;
        }
        internal void StartUpdate(long bytes)
        {
            if (!active) return;
            if (frames.Count == Capacity) throw new InvalidOperationException("GC telemetry frame capacity exceeded.");
            long gross = allocated.Valid && allocated.Count > 0 ? allocated.LastValue : -1;
            int count = GC.CollectionCount(0);
            frames.Add(new Frame { Id = Time.frameCount - 1, Gross = gross, Observer = observerBytes,
                Outside = gross - observerBytes,
                Collections = count - previousCollections });
            previousCollections = count;
            foreach (var marker in markers) marker.Sample();
            double seconds = (Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency;
            if (seconds >= nextHeapPoint)
            {
                heap.Add(new HeapPoint { seconds = seconds, usedBytes = Profiler.GetMonoUsedSizeLong(), reservedBytes = Profiler.GetMonoHeapSizeLong(), collections = count - startCollections });
                nextHeapPoint = seconds + 1;
            }
        }
        internal void EndUpdate(long bytes) { if (active) observerBytes = bytes; }
        internal void RecordGame(long workSteps, ReadOnlySpan<long> scopes, in GridWorld.FrameWorkTimesForQa p)
        {
            if (!active || frames.Count == 0) return;
            var last = frames[frames.Count - 1]; last.WorkSteps = (int)workSteps; last.World = scopes[0]; frames[frames.Count - 1] = last;
            for (int i = 0; i < scopeNames.Length; i++) sections[i].Add(scopes[scopeParts[i]]);
            sections[scopeNames.Length + 0].Add(p.environmentBytes); sections[scopeNames.Length + 1].Add(p.facilitiesBytes); sections[scopeNames.Length + 2].Add(p.physiologyBytes);
            sections[scopeNames.Length + 3].Add(p.dispatchBytes); sections[scopeNames.Length + 4].Add(p.emergenciesBytes); sections[scopeNames.Length + 5].Add(p.constructionBytes);
            sections[scopeNames.Length + 6].Add(p.residentsBytes); sections[scopeNames.Length + 7].Add(p.receptionBytes); sections[scopeNames.Length + 8].Add(p.shopsBytes);
            sections[scopeNames.Length + 9].Add(p.defenseBytes); sections[scopeNames.Length + 10].Add(p.captivityBytes); sections[scopeNames.Length + 11].Add(p.medicineBytes);
            sections[scopeNames.Length + 12].Add(p.explorationBytes); sections[scopeNames.Length + 13].Add(p.lightRefreshBytes);
            sections[scopeNames.Length + 14].Add(p.naturalSourcesBytes); sections[scopeNames.Length + 15].Add(p.facilitySourcesBytes);
            sections[scopeNames.Length + 16].Add(p.clockBytes); sections[scopeNames.Length + 17].Add(p.travelBytes);
        }

        internal Summary Finish(int speed, double seconds, double simulatedSeconds, string outputFolder = null)
        {
            active = false;
            summary.measuredSeconds = seconds; summary.simulatedSeconds = simulatedSeconds;
            summary.collectionCounterDelta = GC.CollectionCount(0) - startCollections;
            foreach (var marker in markers) marker.Sample();
            summary.usedAtEnd = Profiler.GetMonoUsedSizeLong(); summary.reservedAtEnd = Profiler.GetMonoHeapSizeLong();
            // Diagnostic only, after the last accepted frame. The live world and fixed observer buffers remain rooted.
            int beforeCollections = GC.CollectionCount(0); long clock = Stopwatch.GetTimestamp();
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            if (GarbageCollector.isIncremental) GarbageCollector.CollectIncremental(1);
            summary.postRunFullCollectionMs = (Stopwatch.GetTimestamp() - clock) * 1000.0 / Stopwatch.Frequency;
            summary.postRunCollectionCounterDelta = GC.CollectionCount(0) - beforeCollections;
            summary.usedAfterPostRunCollection = Profiler.GetMonoUsedSizeLong(); summary.reservedAfterPostRunCollection = Profiler.GetMonoHeapSizeLong();
            summary.collectionMarkers = new CollectionMarker[markers.Count];
            for (int i = 0; i < markers.Count; i++)
            {
                var marker = markers[i]; var r = marker.Result;
                r.postRunNanoseconds = marker.Recorder.Valid ? marker.StopAndReadPending() : 0;
                r.confirmedByPostRunCollection = r.postRunNanoseconds > 0;
                // Copy: the next speed must not mutate this run's result.
                summary.collectionMarkers[i] = new CollectionMarker { name = r.name, available = r.available,
                    observedFrames = r.observedFrames, invocations = r.invocations, totalNanoseconds = r.totalNanoseconds,
                    maxNanoseconds = r.maxNanoseconds, confirmedByPostRunCollection = r.confirmedByPostRunCollection, postRunNanoseconds = r.postRunNanoseconds };
            }
            summary.sections = sections;
            summary.frameAllocated = Stats(0); summary.benchmarkUpdate = Stats(1); summary.outsideBenchmarkUpdate = Stats(2);
            summary.workFrameWorldTick = Stats(4);
            summary.frameBytesPerGameSecond = summary.frameAllocated.total / simulatedSeconds;
            summary.heap = heap.ToArray();
            string folder = outputFolder ?? Path.GetDirectoryName(Application.consoleLogPath);
            using (var writer = new StreamWriter(Path.Combine(folder, "gc-frames-" + speed + "x.csv")))
            {
                writer.WriteLine("frame,workSteps,allThreadBytes,benchmarkUpdateRangeBytes,outsideBenchmarkRangeBytes,worldTickRangeBytes,collections");
                foreach (var f in frames) writer.WriteLine(string.Join(",", f.Id, f.WorkSteps, f.Gross, f.Observer, f.Outside, f.World, f.Collections));
            }
            File.WriteAllText(Path.Combine(folder, "gc-profile-" + speed + "x.json"), JsonUtility.ToJson(summary, true));
            return summary;
        }
        private Statistic Stats(int kind)
        {
            var result = new Statistic(); int count = 0;
            foreach (var frame in frames)
            {
                if (kind == 4 && frame.WorkSteps == 0) continue;
                long value = kind switch { 0 => frame.Gross, 1 => frame.Observer, 2 => frame.Outside, _ => frame.World };
                if (value < 0) continue;
                scratch[count++] = value; result.total += value; if (value > 0) result.nonzero++;
            }
            result.samples = count;
            if (count == 0) return result;
            Array.Sort(scratch, 0, count); result.mean = result.total / (double)count;
            result.p50 = scratch[(int)Math.Ceiling(count * .5) - 1]; result.p99 = scratch[(int)Math.Ceiling(count * .99) - 1]; result.max = scratch[count - 1];
            return result;
        }
        public void Dispose()
        {
            foreach (var marker in markers) marker.Dispose(); allocated.Dispose();
            Profiler.enabled = profilerWasEnabled; Profiler.SetAreaEnabled(ProfilerArea.CPU, cpuWasEnabled); Profiler.SetAreaEnabled(ProfilerArea.Memory, memoryWasEnabled);
        }
    }
}
#endif
