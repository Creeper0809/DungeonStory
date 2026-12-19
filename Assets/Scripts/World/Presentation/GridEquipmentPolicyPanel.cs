using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridEquipmentPolicyPanel : IDisposable
    {
        private sealed class ResidentRow
        {
            internal Toggle Selection, AlwaysArmed;
            internal Label State;
            internal VisualElement Root;
            internal EventCallback<ChangeEvent<bool>> Changed, ArmedChanged;
        }
        private readonly GridWorldBehaviour host;
        private readonly VisualElement panel = new() { name = "equipment-policy-panel", focusable = true };
        private readonly DropdownField policy = new("장비 정책") { name = "equipment-policy-choice" };
        private readonly FloatField minimum = new("최소 내구도 (%)") { name = "equipment-policy-minimum", value = 50, isDelayed = true };
        private readonly Label count = Text(""), description = Text(""), outcome = Text("");
        private readonly ScrollView residents = new(ScrollViewMode.Vertical) { name = "equipment-policy-residents", horizontalScrollerVisibility = ScrollerVisibility.Hidden };
        private readonly Button all, none, apply, clear, close;
        private readonly Dictionary<string, ResidentRow> rows = new(StringComparer.Ordinal);
        private readonly Dictionary<string, EquipmentPolicyDefinition> definitions = new(StringComparer.Ordinal);
        private readonly HashSet<string> selected = new(StringComparer.Ordinal), present = new(StringComparer.Ordinal);
        private readonly List<string> removed = new();
        private readonly IVisualElementScheduledItem refresh;
        private GridWorld world;
        private bool open, disposed;
        internal bool IsOpen => open;

        internal GridEquipmentPolicyPanel(GridWorldBehaviour host, VisualElement root)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            if (root == null) throw new ArgumentNullException(nameof(root));
            panel.AddToClassList("information-panel");
            var sheet = Resources.Load<StyleSheet>("GridInformationPanel");
            if (sheet != null) panel.styleSheets.Add(sheet);
            panel.style.width = Length.Percent(90); panel.style.maxWidth = 760;
            panel.style.maxHeight = Length.Percent(88); panel.style.top = 30;
            var heading = Row(); heading.Add(Text("주민 장비 정책"));
            close = new Button(Hide) { name = "equipment-policy-close", text = "닫기" }; heading.Add(close); panel.Add(heading);
            HudIcons.Apply(close, "close", false, 16);
            policy.formatListItemCallback = PolicyLabel; policy.formatSelectedValueCallback = PolicyLabel;
            panel.Add(policy); panel.Add(minimum); panel.Add(description);
            var selection = Row();
            all = new Button(SelectAll) { name = "equipment-policy-all", text = "전체 선택" };
            none = new Button(SelectNone) { name = "equipment-policy-none", text = "선택 해제" };
            HudIcons.Apply(all, "select-all", false, 16);
            HudIcons.Apply(none, "select-none", false, 16);
            selection.Add(all); selection.Add(none); selection.Add(count); panel.Add(selection);
            residents.style.minHeight = 80; residents.style.maxHeight = 420; residents.style.flexShrink = 1; panel.Add(residents);
            var commands = Row();
            apply = new Button(Apply) { name = "equipment-policy-apply", text = "선택한 주민에게 적용" }; apply.AddToClassList("campaign-primary");
            clear = new Button(Clear) { name = "equipment-policy-clear", text = "자동 정책 해제" };
            HudIcons.Apply(apply, "check", true, 16);
            HudIcons.Apply(clear, "cancel", true, 16);
            commands.Add(apply); commands.Add(clear); panel.Add(commands); panel.Add(outcome); root.Add(panel);
            policy.RegisterValueChangedCallback(PolicyChanged);
            panel.RegisterCallback<KeyDownEvent>(OnKey); panel.RegisterCallback<DetachFromPanelEvent>(Detached);
            refresh = panel.schedule.Execute(Refresh).Every(500); Hide();
        }

        internal void Show()
        {
            if (disposed) throw new ObjectDisposedException(nameof(GridEquipmentPolicyPanel));
            SelectNone(); outcome.text = ""; open = true; panel.style.display = DisplayStyle.Flex;
            panel.BringToFront(); refresh.Resume(); Refresh(); panel.Focus();
        }
        internal void Hide()
        {
            open = false; panel.style.display = DisplayStyle.None; refresh?.Pause();
            selected.Clear(); foreach (var row in rows.Values) row.Selection.SetValueWithoutNotify(false);
        }
        private void ResetWorld()
        {
            ClearRows(); selected.Clear(); definitions.Clear(); world = host.World; outcome.text = "";
            var choices = new List<string>();
            if (world != null) foreach (var definition in world.EquipmentQuery.Policies) { definitions.Add(definition.Id, definition); choices.Add(definition.Id); }
            policy.choices = choices; policy.SetValueWithoutNotify(choices.Count > 0 ? choices[0] : "");
            UpdatePolicy();
        }
        private void Refresh()
        {
            if (!open || disposed) return;
            if (!ReferenceEquals(world, host.World)) ResetWorld();
            present.Clear();
            if (world != null) foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
            {
                string id = worker.Id; present.Add(id);
                if (!rows.TryGetValue(id, out var row))
                {
                    row = new ResidentRow { Root = new VisualElement(), Selection = new Toggle { text = id }, AlwaysArmed = new Toggle("상시 무장") { name = "equipment-always-armed-" + id }, State = Text("") };
                    row.Root.Add(row.Selection); row.Root.Add(row.AlwaysArmed); row.Root.Add(row.State);
                    row.Root.AddToClassList("equipment-policy-row");
                    row.Changed = evt => { if (evt.newValue) selected.Add(id); else selected.Remove(id); row.Selection.text=(evt.newValue?"✓ ":"")+id;UpdateCount(); };
                    row.ArmedChanged = evt =>
                    {
                        if (!ReferenceEquals(world, host.World) || world == null) { Refresh(); return; }
                        bool accepted = world.Equipment.TrySetAlwaysArmed(id, evt.newValue, out var reason);
                        outcome.text = accepted ? "" : reason;
                        row.AlwaysArmed.SetValueWithoutNotify(world.EquipmentQuery.IsAlwaysArmed(id));
                        Refresh();
                    };
                    row.Selection.RegisterValueChangedCallback(row.Changed);
                    row.AlwaysArmed.RegisterValueChangedCallback(row.ArmedChanged);
                    rows.Add(id, row); residents.Add(row.Root);
                }
                row.AlwaysArmed.SetValueWithoutNotify(world.EquipmentQuery.IsAlwaysArmed(id));
                var assignment = world.EquipmentQuery.ReadPolicy(id);
                row.State.text = assignment.PolicyId == null ? "자동 정책 없음" :
                    PolicyLabel(assignment.PolicyId) + $" · 최소 내구 {assignment.MinimumCondition:P0}";
                if (assignment.ManualOverride) row.State.text += " · 수동 장비 우선";
                if (!string.IsNullOrEmpty(assignment.Status)) row.State.text += "\n" + assignment.Status;
            }
            removed.Clear(); foreach (var id in rows.Keys) if (!present.Contains(id)) removed.Add(id);
            foreach (var id in removed) { RemoveRow(id); selected.Remove(id); }
            UpdateCount();
        }
        private void UpdateCount()
        {
            count.text = $"선택 {selected.Count} / {rows.Count}명";
            apply.SetEnabled(selected.Count > 0 && definitions.ContainsKey(policy.value ?? "")); clear.SetEnabled(selected.Count > 0);
        }
        private void SelectAll() { foreach (var pair in rows) { selected.Add(pair.Key); pair.Value.Selection.SetValueWithoutNotify(true);pair.Value.Selection.text="✓ "+pair.Key; } UpdateCount(); }
        private void SelectNone() { selected.Clear(); foreach (var pair in rows) {pair.Value.Selection.SetValueWithoutNotify(false);pair.Value.Selection.text=pair.Key;} UpdateCount(); }
        private void PolicyChanged(ChangeEvent<string> evt) { UpdatePolicy(); UpdateCount(); }
        private void UpdatePolicy()
        {
            if (!definitions.TryGetValue(policy.value ?? "", out var definition)) { description.text = "사용할 수 있는 장비 정책이 없습니다."; return; }
            minimum.SetValueWithoutNotify((float)(definition.MinimumCondition * 100));
            var labels = new List<string>(); foreach (var rule in definition.Rules) labels.Add(rule.Label);
            description.text = "장비 구성 · " + string.Join(" / ", labels);
        }
        private string PolicyLabel(string id) => id != null && definitions.TryGetValue(id, out var definition) ? definition.Label : id ?? "선택 안 함";
        private void Apply() => Submit(false);
        private void Clear() => Submit(true);
        private void Submit(bool release)
        {
            if (!ReferenceEquals(world, host.World)) { Refresh(); outcome.text = "월드가 바뀌었습니다. 주민을 다시 선택하세요."; return; }
            if (world == null || selected.Count == 0) return;
            if (!release && (!float.IsFinite(minimum.value) || minimum.value < 0 || minimum.value > 100)) { outcome.text = "최소 내구도는 0~100%로 입력하세요."; return; }
            if (!release && !definitions.ContainsKey(policy.value ?? "")) { outcome.text = "적용할 정책을 선택하세요."; return; }
            var actors = new List<string>(selected);
            bool accepted = world.Equipment.TryAssignPolicy(actors, release ? null : policy.value, release ? 0 : minimum.value / 100d, out var reason);
            outcome.text = accepted ? "" : reason;
            Refresh();
        }
        private void OnKey(KeyDownEvent evt) { if (evt.keyCode == KeyCode.Escape) { Hide(); evt.StopPropagation(); } }
        private void Detached(DetachFromPanelEvent evt) { if (ReferenceEquals(evt.target, panel)) Hide(); }
        private void RemoveRow(string id) { var row = rows[id]; row.Selection.UnregisterValueChangedCallback(row.Changed); row.AlwaysArmed.UnregisterValueChangedCallback(row.ArmedChanged); row.Root.RemoveFromHierarchy(); rows.Remove(id); }
        private void ClearRows() { removed.Clear(); removed.AddRange(rows.Keys); foreach (var id in removed) RemoveRow(id); }
        private static Label Text(string text) { var label = new Label(text) { enableRichText = false }; label.AddToClassList("information-text"); return label; }
        private static VisualElement Row() { var row = new VisualElement(); row.AddToClassList("campaign-command-row"); return row; }
        public void Dispose()
        {
            if (disposed) return; Hide(); disposed = true; ClearRows();
            all.clicked -= SelectAll; none.clicked -= SelectNone; apply.clicked -= Apply; clear.clicked -= Clear; close.clicked -= Hide;
            policy.UnregisterValueChangedCallback(PolicyChanged); policy.formatListItemCallback = policy.formatSelectedValueCallback = null;
            panel.UnregisterCallback<KeyDownEvent>(OnKey); panel.UnregisterCallback<DetachFromPanelEvent>(Detached); panel.RemoveFromHierarchy(); world = null;
        }
    }
}
