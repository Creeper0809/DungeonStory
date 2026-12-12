using DungeonStory.World.Industry;
using DungeonStory.World.Environment;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCoolingPanel
    {
        private readonly VisualElement panel;
        private readonly DoubleField target;
        private readonly Button apply;
        private readonly Label state, message;
        private GridWorld world;
        private string facility;
        private (double target, double intake, double exhaust, int requested, float fraction, double removed, double exhausted, bool requestsPower, ThermalTransferStatus status)? shown;
        private long placement;
        private double minimum, maximum;
        internal GridCoolingPanel(VisualElement root)
        {
            panel = root.Q("cooling-settings"); target = panel.Q<DoubleField>("cooling-target");
            apply = panel.Q<Button>("cooling-apply"); state = panel.Q<Label>("cooling-status"); message = panel.Q<Label>("cooling-message");
            apply.clicked += Apply; Hide();
        }
        private void Apply()
        {
            if (world == null) return;
            message.text = world.Facilities.TrySetThermalTarget(facility, target.value) ? string.Empty : $"목표 온도는 {minimum:0.#}~{maximum:0.#}℃ 범위로 입력하세요.";
        }
        internal void Refresh(GridWorld current, in FacilitySnapshot selected)
        {
            if (selected.Cooling is not CoolingControlView cooling) { Hide(); return; }
            if (world != current || facility != selected.Id || placement != selected.PlacementRevision)
            {
                Hide(); world = current; facility = selected.Id; placement = selected.PlacementRevision;
                minimum = selected.Definition.ThermalControl.MinimumTarget; maximum = selected.Definition.ThermalControl.MaximumTarget;
                target.SetValueWithoutNotify(cooling.Target); target.tooltip = $"{minimum:0.#} ~ {maximum:0.#}℃"; message.text = "";
            }
            panel.style.display = DisplayStyle.Flex;
            var display = (cooling.Target, cooling.IntakeTemperature, cooling.ExhaustTemperature, cooling.RequestedPower,
                cooling.PowerFraction, cooling.RemovedPerSecond, cooling.ExhaustedPerSecond, cooling.RequestsPower, cooling.Status);
            if (shown == display) return;
            shown = display;
            string status = cooling.RequestsPower && cooling.RequestedPower > 0 && cooling.PowerFraction <= 0 ? "전력 없음" : StatusLabel(cooling.Status.ToString());
            string text = $"목표 {cooling.Target:0.#}℃ · 흡열측 {cooling.IntakeTemperature:0.#}℃ · 배열측 {cooling.ExhaustTemperature:0.#}℃\n요청 {cooling.RequestedPower} · 공급 {cooling.PowerFraction:P0} · 실제 제거 {cooling.RemovedPerSecond:0.##}/s · 배열 {cooling.ExhaustedPerSecond:0.##}/s · {status}";
            state.text = text;
        }
        private static string StatusLabel(string status) => status switch
        {
            "Ready" => "냉각 준비", "Applied" => "냉각 중", "AtTarget" => "목표 온도 도달",
            "InvalidContact" => "열 접점이 유효하지 않음", "OutdoorIntake" => "흡열측이 실외임",
            "SameRoom" => "흡열측과 배열측이 같은 방임", "ExhaustSaturated" => "배열측 온도 한계",
            "Unavailable" => "냉각 불가", _ => status
        };
        internal void Hide() { world = null; facility = null; shown = null; panel.style.display = DisplayStyle.None; }
        internal void Unbind() { apply.clicked -= Apply; Hide(); }
    }
}
