using System.Collections.Generic;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridCultivationPanel
    {
        private const string MixedChoice = "\u0001mixed-plan";
        private readonly VisualElement panel;
        private readonly DropdownField slot, crop;
        private readonly Toggle repeat;
        private readonly Button apply, clear, selectAll, selectNone;
        private readonly VisualElement slotChecks;
        private readonly Label selectionState;
        private readonly Dictionary<string, Toggle> checks = new();
        private readonly List<string> selectedSlots = new();
        private (int count, string crop, bool repeat, bool mixed)? shownSelection;
        private readonly Label state, message;
        private readonly Dictionary<string, CultivationSlot> slots = new();
        private readonly Dictionary<string, string> labels = new();
        private GridWorld world;
        private string facility;
        private (string crop, string stage, double growth, double moisture, double damage, CultivationJob job, double work, string worker, long harvests, CultivationStatus status)? shown;
        private long placement;
        private int researchRevision = -1;
        internal GridCultivationPanel(VisualElement root)
        {
            panel = root.Q("cultivation-settings"); slot = panel.Q<DropdownField>("cultivation-slot");
            crop = panel.Q<DropdownField>("cultivation-crop"); repeat = panel.Q<Toggle>("cultivation-repeat");
            apply = panel.Q<Button>("cultivation-apply"); clear = panel.Q<Button>("cultivation-clear");
            state = panel.Q<Label>("cultivation-status"); message = panel.Q<Label>("cultivation-message");
            slotChecks = panel.Q("cultivation-slot-checks"); selectionState = panel.Q<Label>("cultivation-selection-status");
            selectAll = panel.Q<Button>("cultivation-select-all"); selectNone = panel.Q<Button>("cultivation-select-none");
            HudIcons.Apply(apply, "seed", true, 16);
            HudIcons.Apply(clear, "cancel", true, 16);
            HudIcons.Apply(selectAll, "select-all", false, 16);
            HudIcons.Apply(selectNone, "select-none", false, 16);
            selectAll.clicked += SelectAll; selectNone.clicked += SelectNone;
            crop.formatListItemCallback = CropLabel; crop.formatSelectedValueCallback = CropLabel;
            slot.RegisterValueChangedCallback(SelectSlot); crop.RegisterValueChangedCallback(SelectCrop); apply.clicked += Apply; clear.clicked += Clear;
            Hide();
        }
        private string CropLabel(string id) => id == MixedChoice ? "혼합 계획 · 작물을 선택하세요" : string.IsNullOrEmpty(id) ? "안 심음" : labels.TryGetValue(id, out var label) ? label : id;
        private void SelectCrop(ChangeEvent<string> change) => RefreshApply();
        private void RefreshApply()
        {
            bool enabled = selectedSlots.Count > 0 && crop.value != MixedChoice;
            string reason = null;
            if (enabled) enabled = world.Crops.CanGrow(crop.value, out reason);
            apply.SetEnabled(enabled); apply.tooltip = reason ?? ""; message.text = reason ?? "";
        }
        private void SelectSlot(ChangeEvent<string> change)
        {
            shown = null;
            if (selectedSlots.Count != 1) return;
            foreach (var pair in checks) pair.Value.SetValueWithoutNotify(pair.Key == slot.value);
            ReadSelection();
        }
        private void SelectAll() => SetSelection(true);
        private void SelectNone() => SetSelection(false);
        private void SetSelection(bool value)
        {
            foreach (var check in checks.Values) check.SetValueWithoutNotify(value);
            ReadSelection();
        }
        private void SelectionChanged(ChangeEvent<bool> change) => ReadSelection();
        private void ReadSelection()
        {
            selectedSlots.Clear();
            foreach (var pair in checks) if (pair.Value.value) selectedSlots.Add(pair.Key);
            LoadSelection();
        }
        private void LoadSelection()
        {
            var choices = new List<string> { "" }; labels.Clear();
            if (selectedSlots.Count > 0)
                foreach (var allowed in slots[selectedSlots[0]].Crops)
                {
                    bool common = true;
                    for (int i = 1; i < selectedSlots.Count && common; i++)
                    {
                        bool found = false;
                        foreach (var candidate in slots[selectedSlots[i]].Crops) if (candidate.Id == allowed.Id) { found = true; break; }
                        common = found;
                    }
                    if (common) { choices.Add(allowed.Id); labels.Add(allowed.Id, allowed.Label + (world.Crops.CanGrow(allowed.Id, out _) ? "" : " · 연구 필요")); }
                }
            var plans = ReadPlans();
            if (plans.mixed) choices.Insert(0, MixedChoice);
            crop.choices = choices;
            crop.SetValueWithoutNotify(plans.mixed ? MixedChoice : plans.crop != null && choices.Contains(plans.crop) ? plans.crop : "");
            repeat.SetValueWithoutNotify(plans.repeat);
            apply.SetEnabled(selectedSlots.Count > 0 && crop.value != MixedChoice); crop.SetEnabled(selectedSlots.Count > 0); repeat.SetEnabled(selectedSlots.Count > 0);
            message.text = ""; shown = null; shownSelection = null; RefreshSelectionStatus(); RefreshApply();
        }
        private (int count, string crop, bool repeat, bool mixed) ReadPlans()
        {
            string planned = null; bool repeating = true, mixed = false, first = true;
            foreach (var key in selectedSlots)
                if (world != null && world.Crops.TryRead(facility, key, out var view))
                {
                    if (first) { planned = view.SelectedCrop; repeating = view.Repeat; first = false; }
                    else if (planned != view.SelectedCrop || repeating != view.Repeat) mixed = true;
                }
            return (selectedSlots.Count, planned, repeating, mixed);
        }
        private void RefreshSelectionStatus()
        {
            if (world != null && researchRevision != world.Research.KnowledgeRevision)
            {
                researchRevision = world.Research.KnowledgeRevision;
                string choice = crop.value; bool looping = repeat.value;
                LoadSelection();
                if (crop.choices.Contains(choice)) crop.SetValueWithoutNotify(choice);
                repeat.SetValueWithoutNotify(looping); RefreshApply(); return;
            }
            var plans = ReadPlans();
            if (shownSelection == plans) return;
            shownSelection = plans;
            selectionState.text = plans.count == 0 ? "적용할 슬롯을 선택하세요." : plans.mixed
                ? $"{plans.count}개 선택 · 현재 계획이 서로 다릅니다. 적용하면 선택한 작물과 반복 설정으로 함께 변경됩니다."
                : $"{plans.count}개 선택 · 현재 계획 {CropLabel(plans.crop)} · 반복 파종 {(plans.repeat ? "켜짐" : "꺼짐")}";
        }
        private void Apply()
        {
            if (world == null) return;
            if (selectedSlots.Count == 0) { message.text = "적용할 슬롯을 선택하세요."; return; }
            if (crop.value == MixedChoice) { message.text = "함께 적용할 작물 또는 안 심음을 선택하세요."; return; }
            message.text = world.Crops.TrySelectCrops(facility, selectedSlots, string.IsNullOrEmpty(crop.value) ? null : crop.value, out var reason, repeat.value)
                ? string.Empty : reason;
        }
        private void Clear()
        {
            if (world != null) message.text = world.Crops.TryClearPlant(facility, slot.value, out var reason) ? string.Empty : reason;
        }
        internal void Refresh(GridWorld current, in FacilitySnapshot selected)
        {
            CultivationSiteDefinition definition = null;
            foreach (var candidate in current.Crops.Definitions) if (candidate.FacilityDefinition == selected.Definition.Id) { definition = candidate; break; }
            if (definition == null) { Hide(); return; }
            if (world != current || facility != selected.Id || placement != selected.PlacementRevision)
            {
                Hide(); world = current; facility = selected.Id; placement = selected.PlacementRevision;
                var choices = new List<string>();
                int ordinal = 0;
                foreach (var item in definition.Slots)
                {
                    slots.Add(item.Key, item); choices.Add(item.Key);
                    var check = new Toggle($"{++ordinal}번 ({item.Offset.X}, {item.Offset.Y})") { name = "cultivation-check-" + item.Key };
                    check.RegisterValueChangedCallback(SelectionChanged); checks.Add(item.Key, check); slotChecks.Add(check);
                }
                slot.choices = choices; slot.SetValueWithoutNotify(choices[0]); checks[choices[0]].SetValueWithoutNotify(true); ReadSelection();
            }
            panel.style.display = DisplayStyle.Flex;
            if (!world.Crops.TryRead(facility, slot.value, out var plot)) { Hide(); return; }
            RefreshSelectionStatus();
            var display = (plot.GrowingCrop, plot.Stage, plot.Growth, plot.Moisture, plot.Damage, plot.Job, plot.Work, plot.Worker, plot.Harvests, plot.Status);
            if (shown == display) return;
            shown = display;
            string text = $"현재 {plot.GrowingCrop ?? "없음"} · 단계 {plot.Stage ?? "-"} · 생장 {plot.Growth:0.0} · 수분 {plot.Moisture:P0} · 손상 {plot.Damage:P0} · 산출 {(definition.HarvestOnGround ? "바닥" : "시설 재고")}\n작업 {plot.Job} · 진행 {plot.Work:0.0} · 담당 {plot.Worker ?? "없음"} · 수확 {plot.Harvests}회 · {Status(plot.Status)}";
            state.text = text;
            clear.SetEnabled(plot.GrowingCrop != null);
        }
        private static string Status(CultivationStatus status) => status switch
        {
            CultivationStatus.Unplanned => "계획 없음", CultivationStatus.Growing => "생장 중", CultivationStatus.AwaitingWorker => "작업자 대기",
            CultivationStatus.Travelling => "작업자 이동 중", CultivationStatus.Working => "작업 중", CultivationStatus.MissingInputs => "재료 대기",
            CultivationStatus.MissingFluid => "급수 대기", CultivationStatus.NoOutputSpace => "수확 공간 대기", _ => "작업 불가"
        };
        internal void Hide()
        {
            world = null; facility = null; shown = null; shownSelection = null;
            foreach (var check in checks.Values) check.UnregisterValueChangedCallback(SelectionChanged);
            checks.Clear(); selectedSlots.Clear(); slotChecks.Clear(); slots.Clear(); labels.Clear(); panel.style.display = DisplayStyle.None;
        }
        internal void Unbind()
        {
            slot.UnregisterValueChangedCallback(SelectSlot); crop.UnregisterValueChangedCallback(SelectCrop); apply.clicked -= Apply; clear.clicked -= Clear;
            selectAll.clicked -= SelectAll; selectNone.clicked -= SelectNone;
            crop.formatListItemCallback = null; crop.formatSelectedValueCallback = null; Hide();
        }
    }
}
