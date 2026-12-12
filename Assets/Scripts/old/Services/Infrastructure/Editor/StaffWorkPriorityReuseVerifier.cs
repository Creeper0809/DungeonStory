#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DungeonStory.Foundation;
using Newtonsoft.Json.Linq;
using Unity.Profiling;
using UnityEngine;
using VContainer;

internal static class StaffWorkPriorityReuseVerifier
{
    internal static bool IsFocused => Environment.GetEnvironmentVariable("DUNGEONSTORY_STAFF_ROW_REUSE_QA") == "1";
    internal static readonly string[] MarkerNames = new[] { "Empty", "100", "300", "Actual" }
        .SelectMany(group => new[] { "Audit.StaffRows." + group + ".Before", "Audit.StaffRows." + group + ".After" }).ToArray();
    private static readonly MethodInfo Update = typeof(StaffWorkPriorityPanel).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
    private static long consumed;

    internal static IEnumerator VerifyActual(IObjectResolver container, Action<JObject> completed)
    {
        var manager = UnityEngine.Object.FindFirstObjectByType<UITabManager>();
        Check(manager != null, "Actual tab manager missing.");
        if (UnityEngine.Object.FindFirstObjectByType<StaffWorkPriorityPanel>() == null)
            manager.ToggleSelectButton(2);
        yield return null;
        var panel = UnityEngine.Object.FindFirstObjectByType<StaffWorkPriorityPanel>();
        Check(panel != null && panel.isActiveAndEnabled, "Actual staff panel did not open.");
        var model = container.Resolve<IStaffWorkPriorityPanelModelBuilder>();
        var rows = model.BuildRows();
        Check(rows.Count > 0, "Actual workforce missing.");
        var actor = rows[0].Character;
        var work = rows[0].Work;
        var workType = BuiltInWorkTypeIds.Research;
        var originalPriority = work.WorkPriorities.GetPriority(workType);
        var originalClock = container.Resolve<IUiClock>();
        var query = (IStaffManagementSurfaceQuery)panel;
        var commands = (IStaffManagementSurfaceCommand)panel;
        var factory = query.UiFactory;
        var clock = new Clock();
        var counting = new CountingModel(model);
        container.Resolve<IGameSpeedController>().SetPaused(true);
        try
        {
            commands.SetManagementMode(false);
            panel.ConstructStaffWorkPriorityPanel(counting, factory, clock);
            Update.Invoke(panel, null);
            Once(counting, "Initial pending update");
            Check(panel.VisibleWorkerCount == rows.Count && panel.VisibleCellCount == rows.Count * WorkTaskCatalog.Definitions.Count,
                "Visible row/cell counts changed.");
            var originalHeader = query.TableRoot.GetChild(0);
            counting.Reset();
            Update.Invoke(panel, null);
            Check(counting.BuildCalls == 0, "Refresh throttle changed.");
            clock.Time = 1f;
            Update.Invoke(panel, null);
            Once(counting, "Unchanged periodic check");
            Check(query.TableRoot.GetChild(0) == originalHeader, "Unchanged table was rebuilt.");

            panel.OnTriggerEvent(new InfoFeedEvent(actor));
            Check(query.TitleText.text.Contains(model.GetDisplayName(actor)), "Selected actor disappeared.");
            var scroll = panel.GetComponentInChildren<UnityEngine.UI.ScrollRect>();
            Check(scroll != null, "Actual staff scroll missing.");
            var content = scroll.content;
            content.anchoredPosition = new Vector2(-35f, 20f);
            var position = content.anchoredPosition;
            work.SetWorkPriority(workType, originalPriority.Next());
            counting.Reset(); clock.Time = 2f;
            Update.Invoke(panel, null);
            Once(counting, "Changed periodic update");
            Check(scroll.content == content && content.anchoredPosition == position
                && query.TitleText.text.Contains(model.GetDisplayName(actor)), "Scroll or selection changed during refresh.");

            string cellName = "Cell_" + actor.GetInstanceID() + "_" + FacilityWorkTypeMap.GetRequired(WorkTaskCatalog.Definitions.First(d => d.WorkTypeId == workType));
            var button = panel.GetComponentsInChildren<UnityEngine.UI.Button>().FirstOrDefault(b => b.name == cellName);
            Check(button != null, "Actual priority cell missing.");
            var beforeClick = work.WorkPriorities.GetPriority(workType);
            counting.Reset(); button.onClick.Invoke();
            Once(counting, "Priority command refresh");
            Check(work.WorkPriorities.GetPriority(workType) == beforeClick.Next(), "Priority button did not change owner state.");
            panel.GetComponentsInChildren<UnityEngine.UI.Button>().First(b => b.name == "P1Action_StaffModeManagement").onClick.Invoke();
            Check(query.IsManagementMode, "Management mode did not open.");
            panel.GetComponentsInChildren<UnityEngine.UI.Button>().First(b => b.name == "P1Action_StaffModePriorities").onClick.Invoke();
            Check(!query.IsManagementMode && query.TitleText.text.Contains(model.GetDisplayName(actor)), "Mode switch lost selection.");

            counting.OverrideRows = Array.Empty<StaffWorkPriorityRowModel>();
            clock.Time = 3f; counting.Reset(); Update.Invoke(panel, null);
            Once(counting, "Empty workforce update");
            Check(panel.VisibleWorkerCount == 0 && panel.VisibleCellCount == 0, "Empty workforce counts changed.");
            counting.OverrideRows = null;
            clock.Time = 4f; counting.Reset(); Update.Invoke(panel, null);
            Once(counting, "Repopulated workforce update");
            Check(panel.VisibleWorkerCount == rows.Count, "New workforce did not appear on the next update.");
            completed(new JObject { ["status"] = "PASS_STAFF_ROW_REUSE_ACTUAL", ["workers"] = rows.Count,
                ["rows_per_update"] = 1, ["hashes_per_update"] = 1, ["throttle_and_unchanged_table"] = true,
                ["priority_owner_command"] = true, ["selection_and_scroll_position"] = true,
                ["management_mode"] = true, ["empty_and_repopulated"] = true,
                ["scroll_scope"] = "content identity/position at synchronous refresh; no rendered screenshot claim" });
        }
        finally
        {
            work.SetWorkPriority(workType, originalPriority);
            panel.ConstructStaffWorkPriorityPanel(model, factory, originalClock);
            panel.Refresh();
            container.Resolve<IGameSpeedController>().SetPaused(false);
        }
    }

    internal static Action CreateRawProbe(IObjectResolver container, CharacterActor actor)
    {
        var workforce = container.Resolve<IStaffWorkforceQueryService>();
        actor = workforce.FindActiveWorkers().First();
        var models = new IStaffWorkPriorityPanelModelBuilder[] {
            new StaffWorkPriorityPanelModelBuilder(new Workforce(workforce, actor, 0)),
            new StaffWorkPriorityPanelModelBuilder(new Workforce(workforce, actor, 100)),
            new StaffWorkPriorityPanelModelBuilder(new Workforce(workforce, actor, 300)),
            container.Resolve<IStaffWorkPriorityPanelModelBuilder>() };
        for (int index = 0; index < models.Length; index++)
        {
            Check(Before(models[index]) == After(models[index]), "Row preparation result/hash changed.");
            if (index < 3) Check(models[index].BuildRows().Count == new[] { 0, 100, 300 }[index], "Controlled workforce size changed.");
        }
        var markers = MarkerNames.Select(name => new ProfilerMarker(name)).ToArray();
        bool reverse = false;
        return () => {
            for (int group = 0; group < models.Length; group++)
                if (reverse) { Run(group, false); Run(group, true); } else { Run(group, true); Run(group, false); }
            reverse = !reverse;
        };
        void Run(int group, bool before)
        {
            using (markers[group * 2 + (before ? 0 : 1)].Auto())
                for (int call = 0; call < 5; call++) consumed += before ? Before(models[group]) : After(models[group]);
        }
    }

    // The previous update/rebuild prepared two row lists and hashed each one.
    private static long Before(IStaffWorkPriorityPanelModelBuilder model)
    {
        int checkedHash = model.CalculateWorkerHash();
        var rows = model.BuildRows();
        int rebuiltHash = model.CalculateWorkerHash(rows);
        Check(checkedHash == rebuiltHash, "Benchmark workforce changed inside a synchronous query.");
        return (long)rebuiltHash + rows.Count;
    }

    private static long After(IStaffWorkPriorityPanelModelBuilder model)
    {
        var rows = model.BuildRows();
        return (long)model.CalculateWorkerHash(rows) + rows.Count;
    }

    private sealed class Workforce : IStaffWorkforceQueryService
    {
        private readonly IStaffWorkforceQueryService original;
        private readonly CharacterActor[] actors;
        internal Workforce(IStaffWorkforceQueryService original, CharacterActor actor, int count)
        { this.original = original; actors = Enumerable.Repeat(actor, count).ToArray(); }
        public IReadOnlyList<CharacterActor> FindActiveWorkers() => actors;
        public bool IsActiveWorker(CharacterActor actor) => original.IsActiveWorker(actor);
        public string GetDisplayName(CharacterActor actor) => original.GetDisplayName(actor);
    }

    private sealed class CountingModel : IStaffWorkPriorityPanelModelBuilder
    {
        private readonly IStaffWorkPriorityPanelModelBuilder inner;
        internal int BuildCalls, HashCalls;
        internal IReadOnlyList<StaffWorkPriorityRowModel> OverrideRows;
        internal CountingModel(IStaffWorkPriorityPanelModelBuilder inner) { this.inner = inner; }
        internal void Reset() { BuildCalls = HashCalls = 0; }
        public IReadOnlyList<StaffWorkPriorityRowModel> BuildRows() { BuildCalls++; return OverrideRows ?? inner.BuildRows(); }
        public int CalculateWorkerHash() => CalculateWorkerHash(BuildRows());
        public int CalculateWorkerHash(IReadOnlyList<StaffWorkPriorityRowModel> rows) { HashCalls++; return inner.CalculateWorkerHash(rows); }
        public string GetDisplayName(CharacterActor actor) => inner.GetDisplayName(actor);
    }
    private sealed class Clock : IUiClock { public float Time { get; set; } public float DeltaTime => 0f; }
    private static void Once(CountingModel model, string stage) => Check(model.BuildCalls == 1 && model.HashCalls == 1, stage + " did not use one row list/hash.");
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
