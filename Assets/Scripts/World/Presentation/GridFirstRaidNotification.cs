using System;
using DungeonStory.World.Campaign;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridFirstRaidNotification : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly ScrollView list;
        private readonly VisualElement letter;
        private readonly Label detail;
        private GridWorld shownWorld;
        private bool visible;
        private string shownText;

        internal GridFirstRaidNotification(GridWorldBehaviour host, ScrollView list)
        {
            this.host = host; this.list = list;
            letter = new VisualElement { name = "first-raid-warning" };
            letter.AddToClassList("event-letter");
            var icon = new Label("!"); icon.AddToClassList("event-letter-icon");
            var copy = new VisualElement(); copy.AddToClassList("event-letter-copy");
            copy.Add(new Label("토벌대 접근"));
            detail = new Label(); copy.Add(detail);
            letter.Add(icon); letter.Add(copy);
        }

        internal bool Refresh()
        {
            var world = host.World;
            bool restored = !ReferenceEquals(shownWorld, world);
            if (restored) { shownWorld = world; visible = false; shownText = null; letter.RemoveFromHierarchy(); }
            var first = world.CampaignProgress?.ReadFirstRaid() ?? default;
            bool active = first.Phase == FirstRaidPhase.Active;
            bool added = active && !visible;
            visible = active;
            if (!active) { letter.RemoveFromHierarchy(); return false; }
            string text = "방어를 준비하세요.";
            if (world.Defense.PlanQuery.TryReadPlan(first.PlanId, out var plan))
                text = plan.PreparationRemaining > 0 ? "출정을 준비하고 있습니다." :
                    plan.Marching ? "던전을 향해 이동 중입니다." : "던전 입구에 도착했습니다.";
            if (shownText != text) { detail.text = text; shownText = text; }
            if (letter.parent == null) list.Add(letter);
            list.style.display = DisplayStyle.Flex;
            return added && !restored;
        }
        public void Dispose() => letter.RemoveFromHierarchy();
    }
}
