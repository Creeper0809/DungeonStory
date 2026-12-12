using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridDrainagePanel
    {
        private readonly VisualElement panel;
        private readonly DoubleField start, stop;
        private readonly Button apply;
        private readonly Label state, message;
        private GridWorld world;
        private string facility;
        private long placement;
        private (int depthTenths, string status)? shown;

        internal GridDrainagePanel(VisualElement root)
        {
            panel = root.Q("drainage-settings");
            start = panel.Q<DoubleField>("drainage-start");
            stop = panel.Q<DoubleField>("drainage-stop");
            apply = panel.Q<Button>("drainage-apply");
            state = panel.Q<Label>("drainage-status");
            message = panel.Q<Label>("drainage-message");
            apply.clicked += Apply;
            Hide();
        }

        private void Apply()
        {
            if (world == null) return;
            message.text = world.Facilities.TrySetDrainageLevels(facility, start.value / 100d, stop.value / 100d)
                ? string.Empty : "0~100% 범위에서 정지 수위를 가동 수위보다 낮게 입력하세요.";
        }

        internal void Refresh(GridWorld current, in FacilitySnapshot selected)
        {
            if (selected.Drainage is not DrainageControlView drainage) { Hide(); return; }
            if (world != current || facility != selected.Id || placement != selected.PlacementRevision)
            {
                Hide();
                world = current;
                facility = selected.Id;
                placement = selected.PlacementRevision;
                start.SetValueWithoutNotify(drainage.StartDepth * 100d);
                stop.SetValueWithoutNotify(drainage.StopDepth * 100d);
                message.text = string.Empty;
            }
            panel.style.display = DisplayStyle.Flex;
            string status = !selected.Operational ? "배수 불가"
                : !drainage.Calling ? "수위 대기"
                : !selected.Definition.LiquidTransfer.TerrainOutlet && selected.FluidUnits >= selected.Definition.FluidCapacity ? "탱크 가득"
                : drainage.PowerFraction <= 0 ? "전력 없음" : "배수 요청";
            var display = ((int)Math.Round(drainage.Depth * 1000d), status);
            if (shown == display) return;
            shown = display;
            state.text = $"현재 수위 {display.Item1 / 10d:0.#}% · {status}";
        }

        internal void Hide()
        {
            world = null;
            facility = null;
            shown = null;
            panel.style.display = DisplayStyle.None;
        }

        internal void Unbind() { apply.clicked -= Apply; Hide(); }
    }
}
