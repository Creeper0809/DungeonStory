#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Diagnostics;

namespace DungeonStory.World.Presentation
{
    // Presentation owns the optional timing hooks; verification owns scenarios and reports.
    internal static class GridFrameTelemetry
    {
        internal enum CpuPart { WorldTick, BoundaryCommand, GridViewRebuild, GasOverlay, FacilityView, CrewDrawing, DefenseDrawing, GroundDrawing, SymbolUpload, CharacterDrawing, CharacterUpload, CharacterComposition, ShotEffects, FacilityLayout, FacilityInventory, FacilityContents, CropDrawing, FireDrawing, Hud, CharacterAnimation, CrewPose, CrewWorkerVisual, CharacterInterpolate, CharacterShadowEnd, CharacterCarriedEnd, CharacterWaterDetails, CrewMemberLook, CrewInteractionPose, CrewDiningPlace, CrewCookSurface, CrewCargo, GridLateUpdate, ExplorationView, Scenery, CameraLighting, ColonyHud }
        private static readonly long[] cpuTicks = new long[(int)CpuPart.ColonyHud + 1];
        private static readonly long[] allocationBytes = new long[(int)CpuPart.ColonyHud + 1];
        private static bool measuringAllocations;
        private static Func<long> readAllocationBytes;
        private static bool nativeProfiling;
        private static readonly Unity.Profiling.ProfilerMarker[] markers = CreateMarkers();
        private static Unity.Profiling.ProfilerMarker[] CreateMarkers()
        {
            var result = new Unity.Profiling.ProfilerMarker[cpuTicks.Length];
            for (int i = 0; i < result.Length; i++) result[i] = new Unity.Profiling.ProfilerMarker("WorldView." + (CpuPart)i);
            return result;
        }
        internal static void SetNativeProfiling(bool enabled) => nativeProfiling = enabled;
        internal static bool Enabled { get; private set; }
        internal static ReadOnlySpan<long> CpuTicks => cpuTicks;
        internal static ReadOnlySpan<long> AllocationBytes => allocationBytes;

        internal static void SetCpuEnabled(bool enabled) => Enabled = enabled;
        internal static void SetAllocationReader(Func<long> reader)
        {
            readAllocationBytes = reader;
            measuringAllocations = reader != null;
        }
        internal static void ResetCounters()
        {
            Array.Clear(cpuTicks, 0, cpuTicks.Length);
            Array.Clear(allocationBytes, 0, allocationBytes.Length);
        }
        internal static void ObserveExternalFrameTiming(bool enabled, Func<long> allocated = null)
        {
            Enabled = enabled;
            readAllocationBytes = allocated;
            measuringAllocations = enabled && allocated != null;
            ResetCounters();
        }
        internal static void TakeExternalFrameTiming(long[] destination, long[] allocations = null)
        {
            Array.Copy(cpuTicks, destination, cpuTicks.Length);
            Array.Clear(cpuTicks, 0, cpuTicks.Length);
            if (allocations != null) Array.Copy(allocationBytes, allocations, allocationBytes.Length);
            Array.Clear(allocationBytes, 0, allocationBytes.Length);
        }
        internal readonly struct CpuScope : IDisposable
        {
            private readonly CpuPart part;
            private readonly long start, allocated;
            private readonly bool profiled;
            internal CpuScope(CpuPart part)
            {
                this.part = part;
                profiled = nativeProfiling;
                if (profiled) markers[(int)part].Begin();
                bool allocationOnly = part == CpuPart.CharacterDrawing || part == CpuPart.CharacterComposition ||
                    part >= CpuPart.CrewPose && part <= CpuPart.CrewCargo;
                start = Enabled && !allocationOnly ? Stopwatch.GetTimestamp() : -1;
                allocated = Enabled && measuringAllocations ? readAllocationBytes() : -1;
            }
            public void Dispose()
            {
                if (start >= 0) cpuTicks[(int)part] += Stopwatch.GetTimestamp() - start;
                if (allocated >= 0) allocationBytes[(int)part] += readAllocationBytes() - allocated;
                if (profiled) markers[(int)part].End();
            }
        }
    }
}
#endif
