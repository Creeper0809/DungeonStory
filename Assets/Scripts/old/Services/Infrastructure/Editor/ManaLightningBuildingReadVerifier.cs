#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Environment;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using VContainer;

internal static class ManaLightningBuildingReadVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_MANA_BUILDING_READ_QA") == "1";
    internal static readonly string[] MarkerNames = { "Audit.ManaBuildings.NoEvent.Before", "Audit.ManaBuildings.NoEvent.After",
        "Audit.ManaBuildings.BeforeWindow.Before", "Audit.ManaBuildings.BeforeWindow.After" };
    private static long consumed;

    internal static JObject VerifyActual(IObjectResolver container)
    {
        var actualWorld = container.Resolve<IBuildingWorldQuery>();
        var world = new CountingBuildings(actualWorld);
        var actual = new SeasonalManaLightningApplicationAdapter(container.Resolve<IGameClock>(), container.Resolve<IGameCalendar>(),
            container.Resolve<ISeasonalEventQuery>(), container.Resolve<IPowerInfrastructureQuery>(), world, container.Resolve<IEnvironmentalFireCommand>());
        actual.Tick();
        int actualReads = world.Reads;
        var clock = new Clock(); var calendar = new Calendar(); var seasonal = new Seasonal(); var power = new Power();
        var adapter = new SeasonalManaLightningApplicationAdapter(clock, calendar, seasonal, power, world, new NoFire());
        var cases = new JArray();
        CheckTick("NoEvent", 0, 0);
        seasonal.Events = new[] { Occurrence("mana:a") };
        calendar.ElapsedSeconds = 9f;
        CheckTick("BeforeWindow", 0, 0);
        calendar.ElapsedSeconds = 10f;
        CheckTick("AtWindowBoundary", 1, 1);
        seasonal.Events = new[] { Occurrence("mana:b"), Occurrence("mana:a") };
        calendar.ElapsedSeconds = 31f; clock.DeltaTime = 25f;
        CheckTick("MultipleEventsAndWindows", 1, 2);
        Check(SeasonalManaLightningApplicationAdapter.TryGetCompletedWindowRange(1, 10f, 6d, 31d, out long first, out long last)
            && first == 1 && last == 3, "Completed window range changed.");
        clock.IsPaused = true;
        CheckTick("Paused", 0, 0);
        clock.IsPaused = false; clock.DeltaTime = float.NaN; world.Reads = 0;
        bool rejected = false;
        try { adapter.Tick(); } catch (InvalidOperationException e) { rejected = e.Message.Contains("finite nonnegative game time"); }
        Check(rejected && world.Reads == 0, "Invalid time was not rejected before reading buildings.");
        return new JObject { ["status"] = "PASS_MANA_BUILDING_READ", ["actualBuildings"] = actualWorld.Buildings.Count,
            ["actualTickBuildingReads"] = actualReads, ["cases"] = cases, ["completedWindows"] = new JArray(first, last),
            ["invalidTimeRejected"] = rejected, ["persistentCacheAdded"] = false,
            ["scope"] = "Actual production Tick and controlled scheduling/read timing; controlled power networks are empty, no fire-ignition completion claim." };

        void CheckTick(string name, int expectedReads, int expectedNetworks)
        {
            world.Reads = 0; power.Reads = 0; adapter.Tick();
            Check(world.Reads == expectedReads && power.Reads == expectedNetworks, name + ": unexpected collection work.");
            cases.Add(new JObject { ["case"] = name, ["buildingReads"] = world.Reads, ["networkReads"] = power.Reads });
        }
    }

    internal static Action CreateRawProbe(IObjectResolver container)
    {
        var world = container.Resolve<IBuildingWorldQuery>();
        var queries = new[] { new Seasonal(), new Seasonal { Events = new[] { Occurrence("mana:benchmark") } } };
        var adapters = queries.Select(query => new SeasonalManaLightningApplicationAdapter(new Clock(), new Calendar(), query, new Power(), world, new NoFire())).ToArray();
        for (int warm = 0; warm < 3; warm++) foreach (var adapter in adapters)
        { consumed += BuildIndex(world).Count; adapter.Tick(); }
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray(); bool reverse = false;
        return () =>
        {
            for (int group = 0; group < adapters.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool before)
        {
            using (markers[group * 2 + (before ? 0 : 1)].Auto()) for (int call = 0; call < 5; call++)
            {
                // In these two no-window cases, the old Tick eagerly built this
                // unused map. The remaining production Tick work is unchanged.
                if (before) consumed += BuildIndex(world).Count;
                adapters[group].Tick(); consumed++;
            }
        }
    }

    private static Dictionary<string, BuildableObject> BuildIndex(IBuildingWorldQuery world) => world.Buildings
        .Where(value => value != null && value.isActiveAndEnabled && !value.isDestroy && value.PersistentInstanceId.IsValid)
        .ToDictionary(value => value.PersistentInstanceId.Value, StringComparer.Ordinal);
    private static V20ActiveEventSaveData Occurrence(string id) => new()
    { instanceId = id, startedAbsoluteDay = 1, deadlineAbsoluteDay = 2, seasonalManaLightning = new() { configured = true, riskWindowSeconds = 10f } };

    private sealed class CountingBuildings : IBuildingWorldQuery
    {
        private readonly IBuildingWorldQuery inner; internal int Reads;
        internal CountingBuildings(IBuildingWorldQuery inner) { this.inner = inner; }
        public int BuildingVersion => inner.BuildingVersion;
        public IReadOnlyList<BuildableObject> Buildings { get { Reads++; return inner.Buildings; } }
    }
    private sealed class Clock : IGameClock
    { public float Time => 9f; public float DeltaTime { get; set; } = 0.25f; public int FrameCount => 1; public bool IsPaused { get; set; } }
    private sealed class Calendar : IGameCalendar
    {
        public int Day => 1; public int Hour => 0; public int Year => 1; public int DayOfYear => 1;
        public Season Season => default; public int DayOfSeason => 1; public long AbsoluteHour => 0;
        public float ElapsedSeconds { get; set; } = 9f; public TimeOfDay TimeOfDay => default; public bool IsRunning => true;
        public CalendarDateTime Current => throw new NotSupportedException();
        public CalendarDateTime GetRegionalTime(int utcOffsetHours) => throw new NotSupportedException();
        public void Start() => throw new NotSupportedException();
        public void SetDateTime(int day, int hour) => throw new NotSupportedException();
    }
    private sealed class Seasonal : ISeasonalEventQuery
    {
        internal IReadOnlyList<V20ActiveEventSaveData> Events = Array.Empty<V20ActiveEventSaveData>();
        public IReadOnlyList<V20ActiveEventSaveData> ActiveSeasonalEvents => Events;
        public IReadOnlyList<V20ActiveEventSaveData> GetManaLightningEvents(int absoluteDay) => Events
            .Where(value => value?.seasonalManaLightning?.configured == true && value.deadlineAbsoluteDay >= absoluteDay)
            .OrderBy(value => value.instanceId, StringComparer.Ordinal).ToArray();
        public float GetWorldWaterRegenerationMultiplier() => throw new NotSupportedException();
        public SeasonalPowerCapacityContribution GetPowerCapacityContribution() => throw new NotSupportedException();
        public SeasonalPipedWaterContribution GetPipedWaterContribution() => throw new NotSupportedException();
    }
    private sealed class Power : IPowerInfrastructureQuery
    {
        internal int Reads; public int Version => 0;
        public IReadOnlyList<PowerNetworkSnapshot> Networks { get { Reads++; return Array.Empty<PowerNetworkSnapshot>(); } }
        public bool IsPowered(BuildableObject building) => throw new NotSupportedException();
        public bool TryGetNode(BuildableObject building, out PowerNodeSnapshot snapshot) => throw new NotSupportedException();
    }
    private sealed class NoFire : IEnvironmentalFireCommand
    {
        public EnvironmentalFireIgnitionResult TryIgnite(EnvironmentalFireIgnitionRequest request) => throw new InvalidOperationException("Unexpected fixture ignition.");
        public EnvironmentalFireSuppressionResult TryApplySuppression(EnvironmentalFireSuppressionCommand command) => throw new NotSupportedException();
        public EnvironmentalFireSuppressionResult TryCancelSuppression(string id) => throw new NotSupportedException();
        public IReadOnlyList<EnvironmentalFireSuppressionResult> ResumePendingSuppressions() => throw new NotSupportedException();
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
#endif
