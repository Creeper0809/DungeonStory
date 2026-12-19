using System;
using DungeonStory.World.Research;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // The objective is derived from the same research, inventory and core as the upgrade command.
    internal sealed class DemoObjectiveHud : IDisposable
    {
        private readonly Button focus;
        private readonly Label level, health;
        private readonly VisualElement vitality;
        private readonly Action inspect;
        private GridWorld previous;
        private int priorHealth, priorCapacity;
        private float hitUntil;
        private bool wasHit;

        internal DemoObjectiveHud(VisualElement root, Action inspect)
        {
            this.inspect = inspect;
            focus = root.Q<Button>("demo-core-focus");
            level = focus.Q<Label>("core-level");
            health = focus.Q<Label>("core-health");
            vitality = focus.Q("core-vitality");
            GridColonyHud.WithIcon(level, "core", 18);
            GridColonyHud.WithIcon(health, "heart", 14);
            focus.clicked += inspect;
        }

        public void Dispose()
        {
            focus.clicked -= inspect;
            GridColonyHud.Unwrap(level);
            GridColonyHud.Unwrap(health);
        }

        internal bool Refresh(GridWorld world, DemoScenarioSO scenario)
        {
            if (!scenario || !world.HasDemoGoal || world.DemoEnded ||
                !world.Facilities.TryGetSnapshot(scenario.DemoCoreId, out var core))
            {
                focus.RemoveFromClassList("core-visible");
                previous = null;
                return false;
            }

            focus.AddToClassList("core-visible");
            bool reset = !ReferenceEquals(previous, world);
            int hp = core.CoreHealth, capacity = core.Definition.CoreCapacity;
            bool damaged = !reset && hp < priorHealth;
            bool critical = hp <= capacity * .25f;
            float now = Time.unscaledTime;
            bool chime = damaged && (now >= hitUntil || critical && priorHealth > capacity * .25f);
            if (reset) hitUntil = 0;
            if (damaged) hitUntil = now + 4;
            bool hit = now < hitUntil;
            if (reset || hp != priorHealth || capacity != priorCapacity || hit != wasHit)
            {
                focus.EnableInClassList("core-hit", hit);
                focus.EnableInClassList("core-critical", critical);
                health.text = $"{(critical ? "위급  " : hit ? "피격  " : "")}{hp} / {capacity}";
                vitality.style.width = Length.Percent(100f * hp / capacity);
                priorHealth = hp;
                priorCapacity = capacity;
                wasHit = hit;
            }
            previous = world;
            var research = world.Research;
            var target = research.FindUpgradeStage(world.DemoCompletionProjectId);
            level.text = research.CurrentStage.Label;
            focus.tooltip = $"데모 목표  {target.Label}\n" + NextStep(world, research.NextUpgrade);
            return chime;
        }

        private static ResearchDefinition Project(ResearchLedger research, string key)
        {
            foreach (var project in research.Projects)
                if (project.Id == key) return project;
            throw new InvalidOperationException("업그레이드 연구 정의를 찾을 수 없습니다. " + key);
        }

        private static string NextStep(GridWorld world, ResearchStageDefinition next)
        {
            var research = world.Research;
            var project = Project(research, next.EntryProject);
            research.TryRead(project.Id, out var state);
            int finished = 0;
            string pending = null, queued = null;
            foreach (string key in project.Prerequisites)
            {
                research.TryRead(key, out var prerequisite);
                if (prerequisite.IsCompleted) finished++;
                else if (prerequisite.IsQueued) queued ??= key;
                else pending ??= key;
            }
            if (finished < project.Prerequisites.Count)
            {
                string progress = $"선행 연구  {finished}/{project.Prerequisites.Count}";
                if (queued == null) return $"{progress}  ·  다음 연구  {Project(research, pending).Label}";
                research.TryRead(queued, out var study);
                var status = study.IsActive ? $"{(int)(study.Work / study.RequiredWork * 100)}%" : "대기";
                return $"{progress}  ·  {Project(research, queued).Label} {status}";
            }
            if (state.MaterialSubmitted || project.Materials.Count == 0)
            {
                if (!state.IsQueued) return $"{next.Label}  ·  {(state.Work > 0 ? "이어서 진행" : "업그레이드 가능")}";
                return state.IsActive ? $"업그레이드 진행  {(int)(state.Work / state.RequiredWork * 100)}%" :
                    "업그레이드 대기";
            }
            int complete = 0;
            string first = null;
            foreach (var material in project.Materials)
            {
                long count;
                if (state.IsQueued && state.MaterialStationId != null &&
                    world.Facilities.TryGetSnapshot(state.MaterialStationId, out var station))
                    count = station.Inventory.Available(material.Item);
                else count = GridFacilityUpgrade.AvailableStock(world, material.Item);
                if (count >= material.Units) complete++;
                else if (first == null)
                {
                    first = $"{material.Label}  {count} / {material.Units}";
                }
            }
            if (first == null) return state.IsQueued ? "재료 입고 완료  ·  작업 대기" :
                $"{next.Label} 업그레이드 가능";
            string action = state.IsQueued ? "재료 입고" : "재료 준비";
            return $"{action}  {complete} / {project.Materials.Count}종  ·  {first}";
        }
    }
}
