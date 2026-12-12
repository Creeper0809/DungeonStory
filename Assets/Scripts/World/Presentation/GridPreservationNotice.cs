using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Industry;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridPreservationNotice
    {
        private readonly Label label;
        private readonly StringBuilder text = new();
        private IReadOnlyList<FacilityPreservationIssue> shown;
        private FacilitySystem owner;
        private float nextRefresh;
        internal GridPreservationNotice(Label label) => this.label = label;
        internal void Refresh(FacilitySystem facilities)
        {
            if (label == null) return;
            bool changedWorld = !ReferenceEquals(owner, facilities);
            if (!changedWorld && Time.unscaledTime < nextRefresh) return;
            owner = facilities; nextRefresh = Time.unscaledTime + .5f;
            var issues = facilities.PreservationIssues;
            if (!changedWorld && ReferenceEquals(shown, issues)) return;
            shown = issues; text.Clear();
            for (int i = 0; i < issues.Count && i < 4; i++)
            {
                if (i > 0) text.Append("   ·   ");
                var issue = issues[i]; text.Append(issue.FacilityId).Append(": ");
                switch (issue.Kind)
                {
                    case FacilityPreservationIssueKind.SpoiledFood: text.Append("부패물 ").Append(issue.Units).Append("개 · 폐기 필요"); break;
                    case FacilityPreservationIssueKind.CoolingPower: text.Append("냉각 전력 부족"); break;
                    case FacilityPreservationIssueKind.CoolingPath: text.Append(PathReason(issue.ThermalStatus)); break;
                }
            }
            if (issues.Count > 4) text.Append("   ·   외 ").Append(issues.Count - 4).Append("건");
            label.text = text.ToString();
            label.style.display = issues.Count == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
        private static string PathReason(Environment.ThermalTransferStatus status) => status switch
        {
            Environment.ThermalTransferStatus.SameRoom => "냉각 중단 · 흡·배기가 같은 방",
            Environment.ThermalTransferStatus.OutdoorIntake => "냉각 중단 · 흡기가 실외",
            Environment.ThermalTransferStatus.ExhaustSaturated => "냉각 중단 · 배기 온도 한계",
            Environment.ThermalTransferStatus.InvalidContact => "냉각 중단 · 흡·배기 위치 확인",
            _ => "냉각 구역 연결 확인"
        };
    }
}
