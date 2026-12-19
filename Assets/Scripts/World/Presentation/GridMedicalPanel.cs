using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridMedicalPanel
    {
        private readonly DropdownField procedure, clinician, supply;
        private readonly Label course, progress;
        private readonly Button start, cancel;
        private readonly VisualElement controls, panel;
        private readonly Toggle expanded;
        private readonly VisualElement tissueControls = new();
        private readonly Dictionary<int, DropdownField> tissueFields = new();
        private readonly List<MedicalTissueChoiceView> tissueChoices = new();
        private readonly List<MedicalTissueSelection> tissueSelections = new();
        private readonly Dictionary<string, string> tissueLabels = new(StringComparer.Ordinal);
        private string tissueProcedure, tissuePatient, tissueSlot;
        private readonly List<string> choices = new();
        private readonly List<BodySubstanceSnapshot> substances = new();
        private readonly List<PregnancyComplicationSnapshot> complications = new();
        private readonly List<BodyImmunitySnapshot> immunity = new();
        private readonly Dictionary<string, string> labels = new(StringComparer.Ordinal);
        private GridWorld boundWorld;
        private readonly GridWorldBehaviour host;

        internal GridMedicalPanel(VisualElement toolbar, GridWorldBehaviour host)
        {
            this.host = host;
            panel = toolbar.Q("medical-panel");
            expanded = toolbar.Q<Toggle>("medical-expanded");
            procedure = toolbar.Q<DropdownField>("medical-procedure");
            clinician = toolbar.Q<DropdownField>("medical-clinician");
            supply = toolbar.Q<DropdownField>("medical-supply");
            course = toolbar.Q<Label>("health-course");
            progress = toolbar.Q<Label>("medical-progress");
            start = toolbar.Q<Button>("facility-medical-start");
            cancel = toolbar.Q<Button>("facility-medical-cancel");
            HudIcons.Apply(start, "medical", true, 16);
            HudIcons.Apply(cancel, "cancel", true, 14);
            controls = toolbar.Q("medical-controls");
            controls.Insert(1, tissueControls);
            procedure.formatListItemCallback = ProcedureLabel;
            procedure.formatSelectedValueCallback = ProcedureLabel;
            clinician.formatListItemCallback = clinician.formatSelectedValueCallback = id => GridDisplayNames.Character(host.World, id);
            supply.formatListItemCallback = supply.formatSelectedValueCallback = id => GridDisplayNames.Place(host, id);
        }

        internal void Unbind()
        {
            procedure.formatListItemCallback = null;
            procedure.formatSelectedValueCallback = null;
            clinician.formatListItemCallback = clinician.formatSelectedValueCallback = null;
            supply.formatListItemCallback = supply.formatSelectedValueCallback = null;
            boundWorld = null;
            choices.Clear();
            labels.Clear();
            substances.Clear();
            complications.Clear();
            immunity.Clear();
            tissueControls.Clear(); tissueFields.Clear(); tissueLabels.Clear(); tissueSelections.Clear(); tissueChoices.Clear();
            tissueProcedure = tissuePatient = tissueSlot = null;
        }

        private string ProcedureLabel(string id) =>
            id != null && labels.TryGetValue(id, out var label) ? label : "처치 선택";

        internal void Refresh(GridWorld world, string patient, string slot, bool acceptsOrders)
        {
            panel.parent.EnableInClassList("medical-open", expanded.value);
            panel.style.display = expanded.value ? DisplayStyle.Flex : DisplayStyle.None;
            if (!expanded.value) return;
            var body = world.Bodies;
            var info = new StringBuilder();
            if (body.TryReadAge(patient, out var age))
                info.Append($"나이 {Math.Floor(age.Years):0}세 · {age.Stage}");
            if (body.TryReadPregnancy(patient, out var pregnancy))
            {
                if (info.Length > 0) info.Append("   |   ");
                info.Append($"{pregnancy.Stage} · 진행 {pregnancy.Progress:P0}");
                if (pregnancy.FetalHealth < 1) info.Append($" · 태아 건강 {pregnancy.FetalHealth:P0}");
                if (pregnancy.UrgentDelivery) info.Append(" · 응급 분만 필요");
            }
            substances.Clear();
            body.CollectSubstances(patient, substances);
            foreach (var substance in substances)
            {
                if (!substance.Toxic && substance.Dependence <= 0 && substance.Withdrawal <= 0 && substance.Tolerance <= 0) continue;
                if (info.Length > 0) info.Append("   |   ");
                info.Append(substance.Label);
                if (substance.Toxic) info.Append(" · 독성");
                if (substance.Dependence > 0) info.Append($" · 의존 {substance.Dependence:P0}");
                if (substance.Withdrawal > 0) info.Append($" · 금단 {substance.Withdrawal:P0}");
                if (substance.Tolerance > 0) info.Append($" · 내성 {substance.Tolerance:P0}");
            }
            complications.Clear();
            body.CollectPregnancyComplications(patient, complications);
            foreach (var complication in complications)
            {
                if (complication.Severity <= 0) continue;
                if (info.Length > 0) info.Append("   |   ");
                info.Append(complication.Label).Append($" · {complication.Severity:P0}");
            }
            immunity.Clear(); body.CollectImmunity(patient, immunity);
            foreach (var memory in immunity)
            {
                if (memory.Protection <= 0 && memory.VaccineProgress >= 1) continue;
                if (info.Length > 0) info.Append("   |   ");
                info.Append(memory.Label).Append($" 면역 {memory.Protection:P0}");
                if (memory.VaccineProgress < 1) info.Append($" · 접종 형성 {memory.VaccineProgress:P0}");
            }
            for (int i = 0; i < body.GetIllnessCount(patient); i++)
            {
                if (!body.TryReadIllness(patient, i, out var condition)) continue;
                if (info.Length > 0) info.Append("   |   ");
                info.Append(condition.Label).Append(condition.Active ? " · 발현" : " · 경과 관찰");
                if (body.TryReadPart(patient, condition.SourceSlot, out var affected)) info.Append(" (").Append(affected.Label).Append(')');
            }
            if (body.TryReadPart(patient, slot, out var part))
            {
                if (part.ImplantId != null) info.Append("   |   장착 · ").Append(part.ImplantLabel);
                if (part.Dressed) info.Append("   |   붕대");
                if (part.Splinted) info.Append("   |   부목");
                if (part.Closed) info.Append($"   |   봉합 · 회복 {part.Health:0.#}/{part.RecoveryTarget:0.#}");
            }
            if (world.Medicine.TryReadRescue(patient, out var rescue))
            {
                string stage = rescue.Phase switch
                {
                    RescuePhase.InBed => "병상 안정 중",
                    RescuePhase.Carrying => "병상으로 이송 중",
                    RescuePhase.Approaching => "구조자 접근 중",
                    RescuePhase.WalkingToBed => "병상으로 이동 중",
                    _ => rescue.BedId == null ? "병상 대기" : "구조자 대기"
                };
                info.Append("   |   ").Append(stage);
                if (rescue.RescuerId != null) info.Append(" · ").Append(GridDisplayNames.Character(world, rescue.RescuerId));
                if (rescue.BedId != null) info.Append(" · ").Append(GridDisplayNames.Place(host, rescue.BedId));
            }
            course.text = info.ToString();
            controls.style.display = acceptsOrders ? DisplayStyle.Flex : DisplayStyle.None;
            if (!acceptsOrders) return;

            if (boundWorld != world)
            {
                boundWorld = world;
                choices.Clear();
                labels.Clear();
                foreach (var spec in world.Medicine.Procedures)
                {
                    labels.Add(spec.Id, spec.Label);
                    choices.Add(spec.Id);
                }
                ApplyChoices(procedure);
            }
            bool requestsCare = world.Construction.Workforce.TryReadWorker(patient, out _) || world.Captivity.TryRead(patient, out _);
            clinician.style.display = requestsCare ? DisplayStyle.None : DisplayStyle.Flex;
            start.text = requestsCare ? "처치 요청" : "처치 시작";
            string material = null;
            foreach (var spec in world.Medicine.Procedures)
                if (spec.Id == procedure.value) { material = spec.RequiredItemId; break; }
            supply.style.display = !requestsCare && material != null ? DisplayStyle.Flex : DisplayStyle.None;
            if (!requestsCare)
            {
                choices.Clear();
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    if (worker.Id != patient && (worker.Autonomy & ResidentAutonomy.Work) != 0) choices.Add(worker.Id);
                ApplyChoices(clinician);
                if (material != null)
                {
                    world.Medicine.ReadSupplyChoices(procedure.value, clinician.value, choices);
                    ApplyChoices(supply);
                }
            }
            bool busy = world.Medicine.TryRead(patient, out var active);
            bool requested = world.Medicine.HasRequest(patient);
            RefreshTissues(world, patient, slot, requestsCare && !busy && !requested);
            string reason;
            bool canStart = requestsCare
                ? world.Medicine.CanRequest(procedure.value, patient, slot, out reason, tissueSelections)
                : world.Medicine.CanStart(procedure.value, clinician.value, patient, slot,
                    material == null ? null : supply.value, out reason);
            start.SetEnabled(canStart);
            cancel.SetEnabled(busy || requested);
            progress.text = busy ? $"{active.Label} · {GridDisplayNames.Character(world, active.ClinicianId)} · {active.Progress:P0}" :
                requested || canStart ? string.Empty : reason;
        }

        private void RefreshTissues(GridWorld world, string patient, string slot, bool visible)
        {
            tissueControls.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            if (!visible) return;
            if (tissueProcedure != procedure.value || tissuePatient != patient || tissueSlot != slot)
            {
                tissueControls.Clear(); tissueFields.Clear();
                tissueProcedure = procedure.value; tissuePatient = patient; tissueSlot = slot;
                foreach (var spec in world.Medicine.Procedures)
                {
                    if (spec.Id != tissueProcedure) continue;
                    foreach (int stage in spec.TissueStages)
                    {
                        var field = new DropdownField(spec.TissueStages.Count == 1 ? "이식 장기" : $"{stage + 1}단계 장기");
                        field.formatListItemCallback = field.formatSelectedValueCallback = TissueLabel;
                        field.choices = new List<string> { string.Empty }; field.SetValueWithoutNotify(string.Empty);
                        tissueFields.Add(stage, field); tissueControls.Add(field);
                    }
                }
            }
            tissueLabels.Clear();
            foreach (var entry in tissueFields)
            {
                world.Medicine.ReadTissueChoices(procedure.value, entry.Key, patient, slot, tissueChoices);
                choices.Clear(); choices.Add(string.Empty);
                foreach (var tissue in tissueChoices)
                {
                    choices.Add(tissue.Instance);
                    tissueLabels[tissue.Instance] = $"{GridDisplayNames.Character(world, tissue.Donor)} · 기능 {tissue.Function:P0} · 보존 {tissue.PreservationSeconds / 60:0.#}분 · 적합";
                }
                // Keep an explicitly selected, unavailable organ visible until the player changes it.
                string selected = entry.Value.value;
                if (!string.IsNullOrEmpty(selected) && !choices.Contains(selected)) choices.Add(selected);
                ApplyChoices(entry.Value);
                entry.Value.SetValueWithoutNotify(selected ?? string.Empty);
            }
            ReadTissueSelection();
        }
        private string TissueLabel(string instance) => string.IsNullOrEmpty(instance) ? "자동 선택" :
            tissueLabels.TryGetValue(instance, out var label) ? label : "사용할 수 없는 장기";
        private void ReadTissueSelection()
        {
            tissueSelections.Clear();
            foreach (var entry in tissueFields)
                if (!string.IsNullOrEmpty(entry.Value.value)) tissueSelections.Add(new MedicalTissueSelection(entry.Key, entry.Value.value));
        }

        private void ApplyChoices(DropdownField field)
        {
            if (field.choices.Count == choices.Count)
            {
                int i = 0;
                while (i < choices.Count && field.choices[i] == choices[i]) i++;
                if (i == choices.Count) return;
            }
            GridSandboxTools.SetChoices(field, new List<string>(choices));
        }

        internal string Submit(string command, GridWorld world, string patient, string slot)
        {
            if (command == "facility-medical-cancel")
                return world.Medicine.TryCancel(patient) ? string.Empty : "진행 중인 처치가 없습니다.";
            if (world.Construction.Workforce.TryReadWorker(patient, out _) || world.Captivity.TryRead(patient, out _))
            {
                ReadTissueSelection();
                return world.Medicine.TryRequest(procedure.value, patient, slot, out string requestReason, tissueSelections) ? string.Empty : requestReason;
            }
            string source = supply.style.display.value == DisplayStyle.None ? null : supply.value;
            return world.Medicine.TryStart(procedure.value, clinician.value, patient, slot, source, out string reason)
                ? string.Empty : reason;
        }
    }
}
