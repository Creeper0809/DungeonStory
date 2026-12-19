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
        private readonly VisualElement letter, icon;
        private readonly Label heading, detail;
        private GridWorld shownWorld;
        private bool hasShown;
        private RaidSignalKind shownKind;
        private long shownPlan;
        private int shownPhase;
        private string shownHeading, shownText;

        internal GridFirstRaidNotification(GridWorldBehaviour host, ScrollView list)
        {
            this.host = host; this.list = list;
            letter = new VisualElement { name = "first-raid-warning" };
            letter.AddToClassList("event-letter");
            icon = HudIcons.Image("raid", 20); icon.AddToClassList("event-letter-icon");
            var copy = new VisualElement(); copy.AddToClassList("event-letter-copy");
            heading = new Label { enableRichText = false }; copy.Add(heading);
            detail = new Label { enableRichText = false }; copy.Add(detail);
            letter.Add(icon); letter.Add(copy);
        }

        internal bool Refresh()
        {
            var world = host.World;
            bool restored = !ReferenceEquals(shownWorld, world);
            if (restored) { shownWorld = world; hasShown = false; shownHeading = shownText = null; letter.RemoveFromHierarchy(); }
            var signal = world.CampaignProgress?.ReadRaidSignal() ?? default;
            var kind = signal.Kind;
            long planId = signal.PlanId;
            if (kind == RaidSignalKind.None)
            {
                var first = world.CampaignProgress?.ReadFirstRaid() ?? default;
                if (first.Phase != FirstRaidPhase.Active) { letter.RemoveFromHierarchy(); return false; }
                kind = RaidSignalKind.Mobilizing; planId = first.PlanId;
            }
            ReadText(world, kind, planId, out string title, out string text, out int phase);
            bool changed = !hasShown || shownKind != kind || shownPlan != planId || shownPhase != phase;
            if (!hasShown || shownKind != kind) HudIcons.SetImage(icon, kind == RaidSignalKind.Mobilizing ? "raid" : "survey");
            hasShown = true; shownKind = kind; shownPlan = planId; shownPhase = phase;
            if (shownHeading != title) { heading.text = title; shownHeading = title; }
            if (shownText != text) { detail.text = text; shownText = text; }
            letter.EnableInClassList("raid-signal-danger", kind == RaidSignalKind.Mobilizing);
            // Keep the action warning visible when discovery history is scrolled.
            if (letter.parent == null) list.parent.Insert(list.parent.IndexOf(list), letter);
            return changed && !restored;
        }

        private static void ReadText(GridWorld world, RaidSignalKind kind, long planId, out string title, out string text, out int phase)
        {
            phase = 0;
            switch (kind)
            {
                case RaidSignalKind.Rumor:
                    title = "외부 소문"; text = "던전 소문이 퍼집니다."; return;
                case RaidSignalKind.Scouting:
                    title = "정찰대 동향"; text = "정찰대가 움직입니다."; return;
                case RaidSignalKind.Support:
                    title = "적의 지원 요청"; text = "다른 거점에 지원을 청합니다."; return;
                case RaidSignalKind.Recovery:
                    title = "전투 뒤 소강"; text = "적이 전열을 정비합니다."; return;
                case RaidSignalKind.Mobilizing:
                    if (!world.Defense.PlanQuery.TryReadPlan(planId, out var plan))
                    { title = "토벌대 동향"; text = "출정 계획을 확인할 수 없습니다."; return; }
                    if (!string.IsNullOrEmpty(plan.Problem))
                    { phase = 1; title = "토벌대 동향"; text = "토벌대가 지체하고 있습니다."; return; }
                    if (plan.PreparationRemaining > 0)
                    { phase = 2; title = "토벌 준비"; text = "토벌대가 출정을 준비합니다."; return; }
                    if (plan.Marching)
                    { phase = 3; title = "토벌대 접근"; text = "던전으로 오고 있습니다."; return; }
                    phase = 4; title = "토벌대 도착"; text = "던전 입구에 도착했습니다."; return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown public raid signal.");
            }
        }
        public void Dispose() => letter.RemoveFromHierarchy();
    }
}
