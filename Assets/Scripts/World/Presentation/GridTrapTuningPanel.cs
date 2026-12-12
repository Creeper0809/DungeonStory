using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Combat;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridTrapTuningPanel
    {
        private sealed class SlotInput
        {
            internal TrapSlotDefinition Slot;
            internal DropdownField Payload;
            internal IntegerField Units;
            internal readonly List<TrapPayloadDefinition> Options = new();
        }
        private readonly VisualElement panel, slots;
        private readonly Label state, preview, message;
        private readonly DropdownField area, trigger, target, eligibility;
        private readonly Toggle armed;
        private readonly Button apply, reset;
        private readonly Func<string, string> itemLabel;
        private readonly List<SlotInput> inputs = new();
        private GridWorld world;
        private string facility;
        private long placement;
        private TrapFrameDefinition frame;
        private TrapLoadoutDefinition draft;
        private bool building;
        private (bool armed, bool pending, double cooldown, string reason, TrapLoadoutDefinition applied, TrapLoadoutDefinition desired)? shown;

        internal GridTrapTuningPanel(VisualElement root, Func<string, string> itemLabel = null)
        {
            this.itemLabel = itemLabel ?? (item => item);
            panel = new VisualElement { name = "trap-tuning-settings" };
            panel.Add(new Label("함정 설정"));
            state = Text("trap-tuning-status"); panel.Add(state);
            slots = new VisualElement { name = "trap-tuning-slots" }; panel.Add(slots);
            area = Choice("감시 범위", "trap-tuning-area");
            trigger = Choice("발동 조건", "trap-tuning-trigger");
            target = Choice("표적 선택", "trap-tuning-target");
            eligibility = Choice("대상 자격", "trap-tuning-eligibility");
            panel.Add(area); panel.Add(trigger); panel.Add(target); panel.Add(eligibility);
            preview = Text("trap-tuning-preview"); panel.Add(preview);
            var actions = new VisualElement(); actions.AddToClassList("tools");
            apply = new Button(Apply) { name = "trap-tuning-apply", text = "설정 적용" };
            reset = new Button(Reload) { name = "trap-tuning-reset", text = "입력 되돌리기" };
            armed = new Toggle("무장") { name = "trap-tuning-armed" };
            armed.RegisterValueChangedCallback(OnArmed);
            actions.Add(apply); actions.Add(reset); actions.Add(armed); panel.Add(actions);
            message = Text("trap-tuning-message"); panel.Add(message);
            root.Add(panel); Hide();
        }
        private static Label Text(string name)
        { var label = new Label { name = name, enableRichText = false }; label.AddToClassList("status"); return label; }
        private DropdownField Choice(string label, string name)
        {
            var choice = new DropdownField(label) { name = name };
            choice.RegisterValueChangedCallback(OnChoice); return choice;
        }
        private void OnChoice(ChangeEvent<string> _) { if (!building) UpdatePreview(); }
        private void OnUnits(ChangeEvent<int> _) { if (!building) UpdatePreview(); }
        private void OnArmed(ChangeEvent<bool> change)
        {
            if (world == null || building) return;
            bool accepted = world.DefenseTuning.TrySetArmed(facility, change.newValue, out var reason);
            message.text = accepted ? (change.newValue ? "무장했습니다." : "무장을 해제했습니다.") : reason;
            ShowState(world.DefenseTuning.Read(facility));
        }
        internal void Refresh(GridWorld current, in FacilitySnapshot selected)
        {
            if (selected.Definition.TrapFrame == null || current.DefenseTuning == null) { Hide(); return; }
            if (world != current || facility != selected.Id || placement != selected.PlacementRevision || !ReferenceEquals(frame, selected.Definition.TrapFrame))
            {
                Hide(); world = current; facility = selected.Id; placement = selected.PlacementRevision; frame = selected.Definition.TrapFrame;
                Build(world.DefenseTuning.Read(facility).Desired); message.text = "설정 변경 시 무장이 해제됩니다. 물품과 부품 설치를 마친 뒤 다시 무장하세요.";
            }
            panel.style.display = DisplayStyle.Flex;
            ShowState(world.DefenseTuning.Read(facility));
        }
        private void Build(TrapLoadoutDefinition selected)
        {
            building = true;
            foreach (var row in inputs)
            { row.Payload.UnregisterValueChangedCallback(OnChoice); row.Units.UnregisterValueChangedCallback(OnUnits); }
            inputs.Clear(); slots.Clear();
            int number = 0;
            foreach (var slot in frame.Slots)
            {
                var row = new SlotInput { Slot = slot };
                row.Payload = Choice($"슬롯 {++number}" + (slot.Required ? " · 필수" : ""), "trap-slot-payload-" + number);
                var labels = new List<string>();
                if (!slot.Required) { row.Options.Add(null); labels.Add("비우기"); }
                foreach (var payload in frame.AllowedPayloads)
                {
                    row.Options.Add(payload); string label = PayloadLabel(payload);
                    if (labels.Contains(label)) label += " · 조합 " + row.Options.Count;
                    labels.Add(label);
                }
                row.Payload.choices = labels;
                row.Units = new IntegerField("1회 사용량") { name = "trap-slot-units-" + number, tooltip = $"최대 {slot.MaximumUnits}개" };
                row.Units.RegisterValueChangedCallback(OnUnits);
                TrapLoadoutSelection? existing = null;
                foreach (var selection in selected.Selections) if (selection.SlotId == slot.Id) { existing = selection; break; }
                int selectedIndex = 0;
                if (existing.HasValue)
                    for (int i = 0; i < row.Options.Count; i++) if (ReferenceEquals(row.Options[i], existing.Value.Payload)) { selectedIndex = i; break; }
                row.Payload.index = labels.Count > 0 ? selectedIndex : -1;
                row.Units.SetValueWithoutNotify(existing?.Units ?? 1);
                var container = new VisualElement(); container.Add(row.Payload); container.Add(row.Units); slots.Add(container); inputs.Add(row);
            }
            SetPolicies(area, frame.AllowedAreas, selected.Area, (policy, i) => ReferenceEquals(policy, DefenseArea.Room) ? "같은 방" : $"범위 {i + 1}");
            SetPolicies(trigger, frame.AllowedTriggers, selected.Trigger, (policy, _) => ReferenceEquals(policy, DefenseTrigger.Entry) ? "진입할 때" : ReferenceEquals(policy, DefenseTrigger.Presence) ? "범위 안에 머무는 동안" : "발동 조건");
            SetPolicies(target, frame.AllowedTargets, selected.Target, (policy, _) => ReferenceEquals(policy, DefenseTarget.All) ? "범위 안 모두" : ReferenceEquals(policy, DefenseTarget.Activating) ? "진입한 인물" : ReferenceEquals(policy, DefenseTarget.Frontmost) ? "목표에 가장 가까운 인물" : ReferenceEquals(policy, DefenseTarget.Nearest) ? "시설에 가장 가까운 인물" : "표적 정책");
            SetPolicies(eligibility, frame.AllowedEligibility, selected.Eligibility, (policy, _) => ReferenceEquals(policy, DefenseEligibility.Hostile) ? "적대 인물" : ReferenceEquals(policy, DefenseEligibility.Unauthorized) ? "통과 허가 없는 인물" : ReferenceEquals(policy, DefenseEligibility.Any) ? "모든 인물" : "대상 자격");
            building = false; UpdatePreview();
        }
        private static void SetPolicies<T>(DropdownField choice, IReadOnlyList<T> policies, T selected, Func<T, int, string> label) where T : class
        {
            var labels = new List<string>(); int selectedIndex = 0;
            for (int i = 0; i < policies.Count; i++) { labels.Add(label(policies[i], i)); if (ReferenceEquals(policies[i], selected)) selectedIndex = i; }
            choice.choices = labels; choice.index = selectedIndex;
        }
        private string PayloadLabel(TrapPayloadDefinition payload) => itemLabel(payload.ItemId) + " · " +
            (payload.Disposition == TrapPayloadDisposition.Consume ? "소모" : payload.Disposition == TrapPayloadDisposition.Recover ? "회수" : "재사용") +
            (payload.Material == null ? "" : " · " + payload.Material.Label);
        private void UpdatePreview()
        {
            if (world == null || building) return;
            draft = null;
            try
            {
                var selections = new List<TrapLoadoutSelection>();
                foreach (var row in inputs)
                {
                    int index = row.Payload.index;
                    if ((uint)index >= row.Options.Count) throw new ArgumentException("충전물을 선택하세요.");
                    var payload = row.Options[index];
                    if (payload != null) selections.Add(new TrapLoadoutSelection(row.Slot.Id, payload, row.Units.value));
                }
                draft = new TrapLoadoutDefinition(selections.ToArray(), frame.AllowedAreas[area.index], frame.AllowedTriggers[trigger.index],
                    frame.AllowedTargets[target.index], frame.AllowedEligibility[eligibility.index]);
                var result = world.DefenseTuning.Preview(facility, draft);
                apply.SetEnabled(result.Valid);
                if (!result.Valid) { preview.text = result.Reason; return; }
                var text = new StringBuilder($"적재 {result.MassGrams / 1000.0:0.###}/{frame.MaximumMassGrams / 1000.0:0.###}kg · 출력 {result.Output:0.##}/{frame.MaximumOutput:0.##} · 재무장 {frame.RearmSeconds:0.##}초");
                foreach (var effect in result.Effects)
                {
                    text.Append('\n');
                    if (effect.ImpactAttack.HasValue) text.Append("타격 ").Append(effect.Amount.ToString("0.##")).Append(" · 관통 ").Append(effect.Penetration.ToString("0.##"));
                    else if (effect.StatusEffects != AmmunitionEffects.None) text.Append("상태 ").Append(StatusLabel(effect.StatusEffects)).Append(" · 강도 ").Append(effect.Amount.ToString("0.##")).Append(" · ").Append(effect.Duration.ToString("0.##")).Append("초");
                    else if (effect.Ignites) text.Append("점화 노출량 ").Append(effect.Amount.ToString("0.##"));
                    else if (effect.Relation != null) text.Append("환경 배출 ").Append(effect.Relation).Append(" · ").Append(effect.Amount.ToString("0.##"));
                    else text.Append("열 투입 ").Append(effect.Amount.ToString("0.##"));
                }
                preview.text = text.ToString();
            }
            catch (ArgumentException exception) { preview.text = exception.Message; apply.SetEnabled(false); }
        }
        private static string StatusLabel(AmmunitionEffects effects)
        {
            var names = new List<string>();
            if ((effects & AmmunitionEffects.Burning) != 0) names.Add("화상");
            if ((effects & AmmunitionEffects.Tranquilized) != 0) names.Add("진정");
            if ((effects & AmmunitionEffects.ManaBlocked) != 0) names.Add("마나 차단");
            return string.Join("·", names);
        }
        private void Apply()
        {
            if (world == null || draft == null) return;
            message.text = world.DefenseTuning.TryConfigure(facility, draft, out var reason) ? "설정을 요청했습니다. 설치 상태를 확인한 뒤 무장하세요." : reason;
            ShowState(world.DefenseTuning.Read(facility));
        }
        private void Reload()
        { if (world != null) { Build(world.DefenseTuning.Read(facility).Desired); message.text = "적용 요청한 설정을 다시 불러왔습니다."; } }
        private void ShowState(DefenseTuningView view)
        {
            var display = (view.Armed, view.Pending, view.Cooldown, view.Reason, view.Applied, view.Desired);
            armed.SetValueWithoutNotify(view.Armed);
            if (shown == display) return;
            shown = display;
            var text = new StringBuilder(view.Armed ? "무장됨" : "무장 해제");
            text.Append(view.Pending ? " · 부품·충전물 도착 대기" : " · 설정 적용됨").Append(" · 재무장 ").Append(view.Cooldown.ToString("0.##")).Append("초");
            if (view.Applied != null)
            {
                text.Append("\n현재 설치: ");
                for (int i = 0; i < view.Applied.Selections.Count; i++)
                { if (i > 0) text.Append(" / "); var row = view.Applied.Selections[i]; text.Append(itemLabel(row.Payload.ItemId)).Append(" × ").Append(row.Units); }
            }
            if (!string.IsNullOrEmpty(view.Reason)) text.Append('\n').Append(view.Reason);
            state.text = text.ToString();
        }
        internal void Hide()
        { world = null; facility = null; frame = null; draft = null; shown = null; panel.style.display = DisplayStyle.None; }
        internal void Unbind()
        {
            Hide();
            foreach (var row in inputs) { row.Payload.UnregisterValueChangedCallback(OnChoice); row.Units.UnregisterValueChangedCallback(OnUnits); }
            inputs.Clear(); area.UnregisterValueChangedCallback(OnChoice); trigger.UnregisterValueChangedCallback(OnChoice);
            target.UnregisterValueChangedCallback(OnChoice); eligibility.UnregisterValueChangedCallback(OnChoice);
            armed.UnregisterValueChangedCallback(OnArmed); apply.clicked -= Apply; reset.clicked -= Reload; panel.RemoveFromHierarchy();
        }
    }
}
