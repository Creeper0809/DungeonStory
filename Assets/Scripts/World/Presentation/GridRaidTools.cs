using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridRaidTools
    {
        private readonly GridWorldBehaviour host;
        private readonly DropdownField invaderKind, objective;
        private readonly Button sendInvader, chooseTarget, announce;
        private readonly IntegerField count;
        private readonly DoubleField interval;
        private readonly DoubleField preparation = new("습격 준비 시간(초)") { name = "raid-preparation", value = 0 };
        private readonly Label notice, results;
        private readonly List<RaidPlanView> plans = new();
        private readonly List<RaidPlanView> shownPlans = new();
        private readonly StringBuilder noticeText = new();
        private GridWorld world;
        private string targetId;
        private long targetPlacement;
        private (int strikes, int cores, int taken, int escaped, int dropped)? shownResults;
        private (int remaining, int active, bool waiting, bool blocked)? shownRaid;
        private (string id, string definition, CellCoord cell, long placement)? shownTarget;
        private bool? shownCampaign;

        internal string SelectedInvaderKind => invaderKind.value;

        internal GridRaidTools(GridWorldBehaviour host, VisualElement toolbar)
        {
            this.host = host;
            invaderKind = toolbar.Q<DropdownField>("invader-kind");
            sendInvader = toolbar.Q<Button>("facility-invade");
            objective = toolbar.Q<DropdownField>("raid-objective");
            chooseTarget = toolbar.Q<Button>("facility-raid-target");
            announce = toolbar.Q<Button>("facility-raid-announce");
            count = toolbar.Q<IntegerField>("raid-count");
            interval = toolbar.Q<DoubleField>("raid-interval");
            interval.parent.Add(preparation);
            notice = toolbar.Q<Label>("raid-notice");
            results = toolbar.Q<Label>("raid-results");
            announce.SetEnabled(false);
            ResetWorld();
        }

        internal void RefreshDefinitions()
        {
            GridSandboxTools.SetChoices(invaderKind, new List<string>(host.World.Defense.InvaderKinds));
            sendInvader.SetEnabled(host.World.CampaignProgress == null && invaderKind.choices.Count > 0);
            GridSandboxTools.SetChoices(objective, new List<string>(host.World.Defense.ObjectiveKinds));
            chooseTarget.SetEnabled(host.World.CampaignProgress == null && !host.World.Defense.RaidInProgress &&
                invaderKind.choices.Count > 0 && objective.choices.Count > 0);
        }

        internal void ResetWorld()
        {
            world = host.World;
            targetId = null; targetPlacement = 0; shownResults = null;
            plans.Clear(); shownPlans.Clear(); noticeText.Clear();
            shownRaid = null; shownTarget = null; shownCampaign = null;
            notice.text = results.text = string.Empty;
            announce.SetEnabled(false);
            RefreshDefinitions();
        }

        internal void BeginTarget()
        {
            if (!ReferenceEquals(world, host.World)) ResetWorld();
            targetId = null; targetPlacement = 0;
        }

        internal bool ChooseTarget(FacilitySnapshot? target, ref string mode, out string status)
        {
            if (!ReferenceEquals(world, host.World)) ResetWorld();
            if (world.CampaignProgress != null)
            {
                status = "캠페인 출발지에서 습격을 계획합니다.";
                return false;
            }
            if (!target.HasValue)
            {
                status = "Select a target facility. Use Inspect and Next layer for overlapping facilities.";
                return false;
            }
            targetId = target.Value.Id;
            targetPlacement = target.Value.PlacementRevision;
            mode = "facility-raid-entry";
            chooseTarget.RemoveFromClassList("chosen");
            status = $"Target {target.Value.Definition.Id} at {target.Value.Cell}. Select the raiders' entry cell.";
            return true;
        }

        internal string Announce(ref string mode)
        {
            if (!ReferenceEquals(world, host.World)) ResetWorld();
            if (world.CampaignProgress != null) return "캠페인 출발지에서 습격을 계획합니다.";
            if (targetId == null || !world.Facilities.TryGetSnapshot(targetId, out var target) || target.PlacementRevision != targetPlacement)
            {
                targetId = null; mode = "facility-raid-target";
                return "Select the target facility again.";
            }
            var entry = host.Selection.SelectedCell;
            if (!entry.HasValue) return "Select the raiders' entry cell.";
            if (!world.Defense.TryPlanRaid(objective.value, targetId, invaderKind.value, entry.Value,
                count.value, interval.value, preparation.value, out var reason)) return reason;
            targetId = null; mode = "facility-inspect";
            return "Raid announced. Customers will evacuate before the raiders enter.";
        }

        internal void SetMode(string mode)
        {
            chooseTarget.EnableInClassList("chosen", mode == "facility-raid-target");
            sendInvader.EnableInClassList("chosen", mode == "facility-invade");
        }

        internal void Refresh()
        {
            if (!ReferenceEquals(world, host.World)) ResetWorld();
            var defense = world.Defense;
            bool manual = world.CampaignProgress == null;
            sendInvader.SetEnabled(manual && invaderKind.choices.Count > 0);
            chooseTarget.SetEnabled(manual && !defense.RaidInProgress && invaderKind.choices.Count > 0 && objective.choices.Count > 0);
            announce.SetEnabled(manual && !defense.RaidInProgress && targetId != null && host.Selection.SelectedCell.HasValue);
            RefreshNotice(defense, !manual);
            var outcomes = (defense.CoreStrikes, defense.DestroyedCores, defense.LootTaken, defense.LootEscaped, defense.LootDropped);
            if (shownResults == outcomes) return;
            shownResults = outcomes;
            bool occurred = defense.CoreStrikes + defense.DestroyedCores + defense.LootTaken + defense.LootEscaped + defense.LootDropped > 0;
            results.style.display = occurred ? DisplayStyle.Flex : DisplayStyle.None;
            results.text = occurred ? $"핵 피격 {defense.CoreStrikes} · 핵 파괴 {defense.DestroyedCores}\n약탈 {defense.LootTaken} · 반출 {defense.LootEscaped} · 회수 가능 {defense.LootDropped}" : string.Empty;
        }

        private void RefreshNotice(DefenseSystem defense, bool campaign)
        {
            defense.PlanQuery.CopyPlans(plans);
            (int remaining, int active, bool waiting, bool blocked)? detail = null;
            if (plans.Count == 1 && defense.TryReadRaid(out var raid))
                detail = (raid.Remaining, raid.Active, raid.WaitingForCustomers, raid.EntryBlocked);
            string selectedTarget = plans.Count == 1 ? plans[0].TargetId : plans.Count == 0 && !campaign ? targetId : null;
            (string id, string definition, CellCoord cell, long placement)? target = null;
            if (selectedTarget != null && world.Facilities.TryGetSnapshot(selectedTarget, out var facility))
                target = (facility.Id, facility.Definition.Id, facility.Cell, facility.PlacementRevision);
            bool changed = shownCampaign != campaign || shownRaid != detail || shownTarget != target || shownPlans.Count != plans.Count;
            for (int i = 0; i < plans.Count && !changed; i++) changed = !SameDisplayedPlan(plans[i], shownPlans[i]);
            if (!changed) return;

            shownCampaign = campaign; shownRaid = detail; shownTarget = target;
            shownPlans.Clear(); shownPlans.AddRange(plans);
            noticeText.Clear();
            for (int i = 0; i < plans.Count; i++)
            {
                if (i > 0) noticeText.AppendLine();
                var plan = plans[i];
                string phase = plan.PreparationRemaining > 0 ? "준비 중" : plan.Marching ? "행군 중"
                    : !string.IsNullOrEmpty(plan.Problem) ? "진행 대기" : "입장/전투 중";
                if (detail.HasValue)
                {
                    if (detail.Value.waiting) phase = "고객 대피 대기";
                    else if (detail.Value.blocked) phase = "입구 막힘";
                }
                noticeText.Append('#').Append(plan.PlanId).Append(" · ").Append(phase).Append(" · 출발 ");
                if (plan.SourceSiteId != null) noticeText.Append(plan.SourceSiteId).Append(" / ");
                noticeText.Append(plan.SourceId ?? "수동 계획").Append(" · ").Append(plan.Label).Append(" · 목표 ");
                if (target.HasValue)
                    noticeText.Append(target.Value.definition).Append(" at ").Append(target.Value.cell.ToString());
                else noticeText.Append(plan.TargetId);
                noticeText.Append(" · ").Append(plan.InvaderKind).Append(" / 입구 ").Append(plan.Entry.ToString())
                    .Append(" · 계획 인원 ").Append(plan.Planned).Append(" · 남은 준비 작업 ").Append(Math.Ceiling(plan.PreparationRemaining));
                if (plan.EstimatedArrivalRemaining.HasValue)
                    noticeText.Append(" · 도착 예상 ").Append(Math.Ceiling(plan.EstimatedArrivalRemaining.Value)).Append("초");
                else noticeText.Append(" · 도착 예상 확인 불가");
                if (detail.HasValue)
                    noticeText.Append(" · 입장 대기 ").Append(detail.Value.remaining).Append(" · 현지 인원 ").Append(detail.Value.active);
                if (!string.IsNullOrEmpty(plan.Problem)) noticeText.Append(" · 문제: ").Append(plan.Problem);
            }
            if (plans.Count == 0)
            {
                if (!campaign && target.HasValue)
                    noticeText.Append("Target ").Append(target.Value.definition).Append(" at ").Append(target.Value.cell.ToString())
                        .Append(" · Select an entry and confirm the raid.");
            }
            notice.text = noticeText.ToString();
            notice.style.display = noticeText.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private static bool SameDisplayedPlan(in RaidPlanView current, in RaidPlanView previous) =>
            current.PlanId == previous.PlanId && current.SourceId == previous.SourceId && current.SourceSiteId == previous.SourceSiteId &&
            current.Label == previous.Label && current.TargetId == previous.TargetId && current.InvaderKind == previous.InvaderKind &&
            current.Entry == previous.Entry && current.Planned == previous.Planned && current.Marching == previous.Marching &&
            (current.PreparationRemaining > 0) == (previous.PreparationRemaining > 0) &&
            Math.Ceiling(current.PreparationRemaining) == Math.Ceiling(previous.PreparationRemaining) &&
            ArrivalSecond(current) == ArrivalSecond(previous) && current.Problem == previous.Problem;

        private static double? ArrivalSecond(in RaidPlanView plan) => plan.EstimatedArrivalRemaining.HasValue
            ? Math.Ceiling(plan.EstimatedArrivalRemaining.Value) : null;

        internal void Dispose() => preparation.RemoveFromHierarchy();
    }
}
