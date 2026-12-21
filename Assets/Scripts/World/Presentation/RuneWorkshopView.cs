using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class RuneWorkshopView : IDisposable
    {
        private const string Selected = "rune-selected";
        private const int SlotWidth = 172, Pitch = SlotWidth + 32;
        private const string Numbers = "①②③④⑤⑥⑦";
        private readonly RuneWorkshopCallbacks callbacks;
        private readonly VisualElement panel, canvas, reactions, relayRow, assembly, engraving, levelLock;
        private readonly ScrollView body, targets, inventory, trace;
        private readonly Button open, engravingTab, assemblyTab, fire, transmute, reengrave, corrupt;
        private readonly Button[] categories, filters;
        private readonly DropdownField relay;
        private readonly DropdownField[] ingredients;
        private readonly Label error, order, cost, buffer, output, overload, hops;
        private readonly Label ghost = new() { pickingMode = PickingMode.Ignore, enableRichText = false };
        private readonly List<(Button Button, Action Handler)> listeners = new();
        private readonly List<VisualElement> hotWires = new();
        private readonly Dictionary<int, Button> slots = new();
        private readonly IVisualElementScheduledItem pulse, playback;
        private RuneWorkshopSnapshotViewModel shown;
        private RuneTestFireResultViewModel result;
        private int step;
        private VisualElement lit;
        private TileDrag drag;
        private bool hasSnapshot, spark, disposed;

        internal bool IsOpen { get; private set; }

        internal RuneWorkshopView(VisualElement document, RuneWorkshopCallbacks callbacks)
        {
            this.callbacks = callbacks;
            panel = document.Q("rune-workshop-panel");
            panel.pickingMode = PickingMode.Position;
            open = document.Q<Button>("rune-workshop-open");
            body = panel.Q<ScrollView>("rune-body");
            body.contentViewport.RegisterCallback<GeometryChangedEvent>(ResizeBody);
            targets = panel.Q<ScrollView>("rune-target-list");
            inventory = panel.Q<ScrollView>("rune-inventory-list");
            trace = panel.Q<ScrollView>("rune-test-trace");
            assembly = panel.Q("rune-assembly");
            engraving = panel.Q("rune-engraving");
            canvas = panel.Q("rune-tree-canvas");
            reactions = panel.Q("rune-reactions");
            levelLock = panel.Q("rune-level-lock");
            relayRow = panel.Q("rune-relay-row");
            relay = panel.Q<DropdownField>("rune-relay-target");
            relay.RegisterValueChangedCallback(ChangeRelay);
            hops = panel.Q<Label>("rune-relay-hops");
            error = panel.Q<Label>("rune-error");
            order = panel.Q<Label>("rune-order");
            cost = panel.Q<Label>("rune-cost");
            buffer = panel.Q<Label>("rune-buffer");
            output = panel.Q<Label>("rune-output");
            overload = panel.Q<Label>("rune-overload");
            Bind("rune-workshop-close", Close);
            assemblyTab = Bind("rune-assembly-tab", () => callbacks.OnSelectSubTab(RuneWorkshopTab.Assembly));
            engravingTab = Bind("rune-engraving-tab", () => callbacks.OnSelectSubTab(RuneWorkshopTab.Engraving));
            engravingTab.SetEnabled(false);
            categories = new[]
            {
                Bind("rune-traps", () => callbacks.OnSelectCategory(RuneHostCategory.Trap)),
                Bind("rune-weapons", () => callbacks.OnSelectCategory(RuneHostCategory.Weapon)),
                Bind("rune-residents", () => callbacks.OnSelectCategory(RuneHostCategory.Resident))
            };
            filters = new[]
            {
                Bind("rune-all", () => callbacks.OnFilterInventory(RuneInventoryFilter.All)),
                Bind("rune-actions", () => callbacks.OnFilterInventory(RuneInventoryFilter.Action)),
                Bind("rune-buffs", () => callbacks.OnFilterInventory(RuneInventoryFilter.Buff)),
                Bind("rune-structures", () => callbacks.OnFilterInventory(RuneInventoryFilter.Structure))
            };
            fire = Bind("rune-test-fire-btn", callbacks.OnTestFire);
            fire.SetEnabled(false);
            ingredients = new[]
            {
                panel.Q<DropdownField>("rune-input-1"), panel.Q<DropdownField>("rune-input-2"),
                panel.Q<DropdownField>("rune-input-3"), panel.Q<DropdownField>("rune-catalyst")
            };
            foreach (var field in ingredients) field.RegisterValueChangedCallback(ChangeIngredient);
            transmute = Bind("rune-transmute", Transmute);
            reengrave = Bind("rune-reengrave", callbacks.OnReengravePattern);
            corrupt = Bind("rune-corrupt", callbacks.OnCorruptPattern);
            ghost.AddToClassList("rune-ghost");
            Visible(ghost, false);
            panel.Add(ghost);
            pulse = panel.schedule.Execute(Pulse).Every(185);
            pulse.Pause();
            playback = panel.schedule.Execute(AdvanceTrace).Every(260);
            playback.Pause();
        }

        private Button Bind(string name, Action callback)
        {
            var button = panel.Q<Button>(name);
            button.clicked += callback;
            listeners.Add((button, callback));
            return button;
        }

        private void ResizeBody(GeometryChangedEvent evt)
        {
            // 양방향 스크롤 안에서도 세 열과 내부 목록의 높이를 창에 맞춘다.
            var columns = body.contentContainer[0];
            columns.style.width = evt.newRect.width;
            columns.style.height = evt.newRect.height;
        }

        private static void Visible(VisualElement element, bool visible) =>
            element.EnableInClassList("rune-hidden", !visible);

        private static void Text(Label label, string text)
        {
            label.text = text;
            Visible(label, !string.IsNullOrEmpty(text));
        }

        private void Close()
        {
            SetOpen(false);
            callbacks.OnClose();
        }

        internal void SetOpen(bool open)
        {
            if (disposed || open == IsOpen) return;
            IsOpen = open;
            panel.EnableInClassList("rune-open", open);
            this.open.EnableInClassList(Selected, open);
            if (open)
            {
                panel.BringToFront();
                assemblyTab.Focus();
            }
            else
            {
                drag?.Cancel();
                ResetTrace();
                ClearError();
                ResetIngredients();
                hasSnapshot = false;
            }
            UpdatePulse();
        }

        internal void ApplySnapshot(in RuneWorkshopSnapshotViewModel snapshot)
        {
            if (disposed) return;
            bool sameTarget = hasSnapshot && shown.Category == snapshot.Category && shown.TargetId == snapshot.TargetId;
            bool sameRevision = sameTarget && shown.Revision == snapshot.Revision;
            bool sameTab = sameTarget && shown.Tab == snapshot.Tab;
            bool sameFilter = sameTarget && shown.Filter == snapshot.Filter;
            if (sameRevision && sameTab && sameFilter && shown.SelectedSlot == snapshot.SelectedSlot) return;

            if (!sameTab || !sameRevision) ResetTrace();
            if (!sameTab) ResetIngredients();
            if (!sameRevision || !sameFilter || !sameTab) drag?.Cancel();
            shown = snapshot;
            hasSnapshot = true;
            ClearError();
            if (!sameRevision)
            {
                Select(categories, (int)shown.Category);
                ShowTargets();
                ShowTree();
                ShowPreview(shown.Preview);
                Visible(relayRow, shown.RelayTargets != null);
                Choices(relay, shown.RelayTargets, shown.RelayTargetId, "대상 선택");
                hops.text = shown.RelayHops;
            }
            if (!sameRevision || !sameFilter)
            {
                Select(filters, (int)shown.Filter);
                ShowInventory();
            }
            if (!sameRevision || !sameTab)
            {
                bool unlocked = shown.Engraving.Unlocked;
                bool edit = IsAssembly;
                engravingTab.SetEnabled(unlocked);
                Visible(levelLock, !unlocked);
                assemblyTab.EnableInClassList(Selected, edit);
                engravingTab.EnableInClassList(Selected, !edit);
                Visible(assembly, edit);
                Visible(engraving, !edit);
                inventory.SetEnabled(edit);
                if (!edit) ShowEngraving(shown.Engraving);
                UpdatePulse();
            }
            foreach (var slot in slots) slot.Value.EnableInClassList(Selected, slot.Key == shown.SelectedSlot);
        }

        private bool IsAssembly => shown.Tab == RuneWorkshopTab.Assembly || !shown.Engraving.Unlocked;

        private static void Select(Button[] buttons, int index)
        {
            for (int i = 0; i < buttons.Length; i++) buttons[i].EnableInClassList(Selected, i == index);
        }

        internal void ShowError(string message)
        {
            Text(error, string.IsNullOrWhiteSpace(message) ? shown.Preview.Error : message);
        }

        internal void ClearError() => Text(error, shown.Preview.Error);

        private static Label Badge(VisualElement parent, string caption, string style = null)
        {
            var label = new Label(caption) { pickingMode = PickingMode.Ignore, enableRichText = false };
            label.AddToClassList("rune-badge");
            if (style != null) label.AddToClassList(style);
            parent.Add(label);
            return label;
        }

        private static VisualElement Row(VisualElement parent)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("rune-row");
            parent.Add(row);
            return row;
        }

        private void ShowTargets()
        {
            targets.Clear();
            if (shown.Targets == null || shown.Targets.Count == 0)
            {
                targets.Add(new Label("대상 없음"));
                return;
            }
            for (int i = 0; i < shown.Targets.Count; i++)
            {
                var target = shown.Targets[i];
                string id = target.Id;
                var button = new Button(() => callbacks.OnSelectTarget(id));
                button.AddToClassList("rune-target");
                button.EnableInClassList(Selected, id == shown.TargetId);
                button.Add(new Label(target.Name) { pickingMode = PickingMode.Ignore, enableRichText = false });
                var badges = Row(button);
                Badge(badges, target.PatternTier);
                if (!string.IsNullOrEmpty(target.Buffer)) Badge(badges, target.Buffer);
                Badge(badges, $"과부하 {target.OverloadPercent:0.##}%", target.Warning ? "rune-warning" : null);
                targets.Add(button);
            }
        }

        private void ShowPreview(RunePreviewViewModel preview)
        {
            Text(order, preview.Order);
            reactions.Clear();
            AddReactions(reactions, preview.Reactions);
            Text(cost, preview.Cost);
            Text(buffer, preview.Buffer);
            Text(output, preview.OutputAndRearm);
            Text(overload, shown.TargetId == null ? null : $"과부하 {preview.OverloadPercent:0.##}%");
            overload.EnableInClassList("rune-warning", preview.Warning);
            fire.SetEnabled(preview.CanTestFire);
        }

        private static void AddReactions(VisualElement parent, IReadOnlyList<string> names)
        {
            for (int i = 0; i < (names?.Count ?? 0); i++) Badge(parent, names[i], "rune-reaction");
        }

        private void ShowTree()
        {
            canvas.Clear();
            slots.Clear();
            hotWires.Clear();
            var nodes = shown.Slots;
            int count = nodes?.Count ?? 0;
            int width = 0, rows = 0, bindings = 0;
            for (int i = 0; i < count; i++)
            {
                var node = nodes[i];
                width = Math.Max(width, node.Column * Pitch + SlotWidth);
                rows = Math.Max(rows, node.Row + 1);
                bindings = Math.Max(bindings, node.Bindings?.Count ?? 0);
            }
            int rowHeight = 94 + bindings * 55;
            canvas.style.width = width;
            canvas.style.height = rows * rowHeight;
            for (int i = 0; i < count; i++)
            {
                var node = nodes[i];
                Connect(node.ParentId, node, rowHeight);
                Connect(node.SecondParentId, node, rowHeight);
            }
            for (int i = 0; i < count; i++) AddSlot(nodes[i], rowHeight);
        }

        private void Connect(int? from, RuneSlotNodeViewModel node, int height)
        {
            if (!from.HasValue) return;
            for (int i = 0; i < shown.Slots.Count; i++)
            {
                var parent = shown.Slots[i];
                if (parent.SlotId != from.Value) continue;
                int left = parent.Column * Pitch + SlotWidth;
                int right = node.Column * Pitch;
                int middle = (left + right) / 2;
                int start = parent.Row * height + 25;
                int end = node.Row * height + 25;
                Wire(left, start, middle - left + 3, 3, node.Overloaded);
                if (start != end) Wire(middle, Math.Min(start, end), 3, Math.Abs(start - end), node.Overloaded);
                Wire(middle, end, right - middle, 3, node.Overloaded);
                return;
            }
        }

        private void Wire(int x, int y, int width, int height, bool hot)
        {
            var wire = new VisualElement { pickingMode = PickingMode.Ignore };
            wire.AddToClassList("rune-wire");
            if (hot)
            {
                wire.AddToClassList("rune-wire-overload");
                hotWires.Add(wire);
            }
            wire.style.left = x;
            wire.style.top = y;
            wire.style.width = width;
            wire.style.height = height;
            canvas.Add(wire);
        }

        private void UpdatePulse()
        {
            if (IsOpen && IsAssembly && hotWires.Count > 0) pulse.Resume();
            else pulse.Pause();
        }

        private void Pulse()
        {
            spark = !spark;
            for (int i = 0; i < hotWires.Count; i++) hotWires[i].EnableInClassList("rune-spark", spark);
        }

        private void AddSlot(RuneSlotNodeViewModel node, int height)
        {
            int id = node.SlotId;
            var slot = new VisualElement { userData = id };
            slot.AddToClassList("rune-slot");
            slot.EnableInClassList("rune-slot-trigger", node.IsTrigger);
            slot.EnableInClassList("rune-slot-cracked", node.Cracked || node.Overloaded);
            slot.EnableInClassList("rune-slot-corrupted", node.Corrupted);
            slot.EnableInClassList("rune-slot-locked", node.Locked);
            slot.style.left = node.Column * Pitch;
            slot.style.top = node.Row * height + 5;
            slot.style.width = SlotWidth;
            canvas.Add(slot);
            var row = Row(slot);
            string number = node.Order > 0 && node.Order <= Numbers.Length ? Numbers[node.Order - 1] + " " : "";
            if (node.IsTrigger)
            {
                if (node.Movable) row.Add(new Button(() => callbacks.OnShiftTrigger(-1)) { text = "◀" });
                var trigger = new Label(number + "★[트리거]");
                trigger.AddToClassList("rune-fill");
                row.Add(trigger);
                if (node.Movable) row.Add(new Button(() => callbacks.OnShiftTrigger(1)) { text = "▶" });
                if (!string.IsNullOrEmpty(node.Name)) slot.Add(new Label(node.Name));
            }
            else
            {
                var button = new Button(() => callbacks.OnSelectSlot(id))
                    { text = number + (node.Name ?? "빈 슬롯"), enableRichText = false };
                button.AddToClassList("rune-fill");
                row.Add(button);
                slots.Add(id, button);
                if (node.Equipped) row.Add(new Button(() => callbacks.OnUnequipSlot(id)) { text = "해제" });
            }
            if (node.Cracked || node.Corrupted || node.Locked)
                slot.Add(new Label((node.Cracked ? "균열 " : "") + (node.Corrupted ? "타락 " : "") + (node.Locked ? "잠금" : "")));
            for (int i = 0; i < (node.Bindings?.Count ?? 0); i++)
            {
                int index = i;
                var binding = node.Bindings[i];
                var field = new DropdownField();
                Choices(field, binding.Options, binding.SelectedId, "재료 선택");
                field.RegisterValueChangedCallback(evt =>
                {
                    field.SetValueWithoutNotify(evt.previousValue);
                    callbacks.OnBindSlotItem(id, index, evt.newValue);
                });
                slot.Add(field);
                slot.Add(new Label(binding.Stock));
            }
            slot.SetEnabled(!node.Locked);
        }

        private static void Choices(DropdownField field, IReadOnlyList<RuneItemOptionViewModel> options,
            string selected, string prompt)
        {
            var keys = new List<string>(options?.Count ?? 0);
            for (int i = 0; i < (options?.Count ?? 0); i++) keys.Add(options[i].Id);
            string Caption(string key)
            {
                int index = keys.IndexOf(key);
                return index < 0 ? prompt : options[index].Label;
            }
            field.formatListItemCallback = field.formatSelectedValueCallback = Caption;
            field.choices = keys;
            field.SetValueWithoutNotify(keys.Contains(selected) ? selected : null);
            field.SetEnabled(keys.Count > 0);
        }

        private void ChangeRelay(ChangeEvent<string> evt)
        {
            relay.SetValueWithoutNotify(evt.previousValue);
            callbacks.OnSelectRelayTarget(evt.newValue);
        }

        private void ShowEngraving(RuneEngravingStateViewModel state)
        {
            for (int i = 0; i < ingredients.Length; i++)
            {
                bool catalyst = i == 3;
                var field = ingredients[i];
                Choices(field, catalyst ? state.Catalysts : state.Inputs, field.value,
                    catalyst ? "촉매 선택" : $"하위 기질 {i + 1}");
            }
            UpdateTransmute();
            Text(panel.Q<Label>("rune-transmute-cost"), state.TransmuteCost);
            Text(panel.Q<Label>("rune-pattern"), state.Pattern);
            Text(panel.Q<Label>("rune-charges"), $"무료 {state.FreeCharges}회");
            Text(panel.Q<Label>("rune-odds"), $"대박 {state.JackpotPercent:0.##}% · 균열 {state.CrackPercent:0.##}%");
            Text(panel.Q<Label>("rune-corruption-status"), state.CorruptionStatus);
            reengrave.SetEnabled(state.CanReengrave);
            corrupt.SetEnabled(state.CanCorrupt);
        }

        private void ResetIngredients()
        {
            foreach (var field in ingredients) field.SetValueWithoutNotify(null);
        }

        private void ChangeIngredient(ChangeEvent<string> evt) => UpdateTransmute();

        private void UpdateTransmute()
        {
            bool ready = shown.Engraving.CanTransmute;
            foreach (var field in ingredients) ready &= !string.IsNullOrEmpty(field.value);
            transmute.SetEnabled(ready);
        }

        private void Transmute() => callbacks.OnTransmuteCatalyst(ingredients[0].value, ingredients[1].value,
            ingredients[2].value, ingredients[3].value);

        internal void ApplyTestFireResult(in RuneTestFireResultViewModel result)
        {
            if (!IsOpen || !IsAssembly) return;
            ResetTrace();
            ShowError(result.Error);
            this.result = result;
            playback.Resume();
            AdvanceTrace();
        }

        private void AdvanceTrace()
        {
            lit?.RemoveFromClassList("rune-lit");
            lit = null;
            if (step < (result.Steps?.Count ?? 0))
            {
                var current = result.Steps[step++];
                if (current.SlotId.HasValue)
                {
                    for (int i = 0; i < canvas.childCount; i++)
                    {
                        if (!(canvas[i].userData is int id) || id != current.SlotId.Value) continue;
                        lit = canvas[i];
                        lit.AddToClassList("rune-lit");
                        break;
                    }
                }
                Badge(trace, $"{step}  {current.Text}");
                AddReactions(trace, current.Reactions);
                return;
            }
            if (!string.IsNullOrEmpty(result.DummyHit)) Badge(trace, result.DummyHit);
            if (!string.IsNullOrEmpty(result.Backlash)) Badge(trace, result.Backlash, "rune-warning");
            playback.Pause();
        }

        private void ResetTrace()
        {
            playback.Pause();
            lit?.RemoveFromClassList("rune-lit");
            lit = null;
            step = 0;
            result = default;
            trace.Clear();
        }

        private void ShowInventory()
        {
            inventory.Clear();
            if (shown.Inventory == null || shown.Inventory.Count == 0)
            {
                inventory.Add(new Label("보유 기질 없음"));
                return;
            }
            for (int i = 0; i < shown.Inventory.Count; i++)
            {
                var item = shown.Inventory[i];
                string id = item.Id;
                var tile = new Button(() => Equip(shown.SelectedSlot, id))
                    { text = $"{item.Name} ×{item.Count}", tooltip = item.Hint, enableRichText = false };
                tile.AddToClassList("rune-tile");
                if (!string.IsNullOrEmpty(item.Hint)) tile.AddToClassList("hud-hint");
                tile.SetEnabled(item.Available);
                tile.AddManipulator(new TileDrag(this, id));
                inventory.Add(tile);
            }
        }

        private void Equip(int? id, string rune)
        {
            if (!IsOpen || !IsAssembly) return;
            if (!id.HasValue || !slots.TryGetValue(id.Value, out var button) || !button.enabledInHierarchy)
            {
                ShowError("장착할 슬롯을 선택하세요.");
                return;
            }
            callbacks.OnEquipRune(id.Value, rune);
        }

        private VisualElement DropSlot(Vector2 point)
        {
            for (var hit = panel.panel.Pick(point); hit != null && hit != panel; hit = hit.parent)
                if (hit.parent == canvas && hit.enabledInHierarchy && hit.userData is int id && slots.ContainsKey(id))
                    return hit;
            return null;
        }

        private sealed class TileDrag : PointerManipulator
        {
            private readonly RuneWorkshopView view;
            private readonly string id;
            private int pointer;
            private Vector2 start;
            private bool moving;
            private VisualElement hover;

            internal TileDrag(RuneWorkshopView view, string id)
            {
                this.view = view;
                this.id = id;
            }

            protected override void RegisterCallbacksOnTarget()
            {
                target.RegisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
                target.RegisterCallback<PointerMoveEvent>(Move, TrickleDown.TrickleDown);
                target.RegisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
                target.RegisterCallback<PointerCancelEvent>(Abort);
                target.RegisterCallback<PointerCaptureOutEvent>(Lost);
            }

            protected override void UnregisterCallbacksFromTarget()
            {
                Cancel();
                target.UnregisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
                target.UnregisterCallback<PointerMoveEvent>(Move, TrickleDown.TrickleDown);
                target.UnregisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
                target.UnregisterCallback<PointerCancelEvent>(Abort);
                target.UnregisterCallback<PointerCaptureOutEvent>(Lost);
            }

            private void Down(PointerDownEvent evt)
            {
                if (evt.button != 0 || view.drag != null || !target.enabledInHierarchy) return;
                view.drag = this;
                start = evt.position;
                pointer = evt.pointerId;
                target.CapturePointer(pointer);
                evt.StopImmediatePropagation();
            }

            private void Move(PointerMoveEvent evt)
            {
                if (view.drag != this || evt.pointerId != pointer) return;
                evt.StopImmediatePropagation();
                if (!moving)
                {
                    if (((Vector2)evt.position - start).sqrMagnitude < 25f) return;
                    moving = true;
                    view.ghost.text = ((Button)target).text;
                    Visible(view.ghost, true);
                }
                var point = view.panel.WorldToLocal(evt.position);
                view.ghost.style.left = point.x + 12;
                view.ghost.style.top = point.y + 12;
                var next = view.DropSlot(evt.position);
                if (next == hover) return;
                hover?.RemoveFromClassList("rune-drop");
                hover = next;
                hover?.AddToClassList("rune-drop");
            }

            private void Up(PointerUpEvent evt)
            {
                if (view.drag != this || evt.pointerId != pointer || evt.button != 0) return;
                evt.StopImmediatePropagation();
                var slot = moving ? view.DropSlot(evt.position) : null;
                bool click = !moving && target.worldBound.Contains(evt.position);
                Cancel();
                if (slot != null) view.Equip((int)slot.userData, id);
                else if (click) view.Equip(view.shown.SelectedSlot, id);
            }

            private void Abort(PointerCancelEvent evt) { if (evt.pointerId == pointer) Cancel(); }
            private void Lost(PointerCaptureOutEvent evt) { if (evt.pointerId == pointer) Cancel(); }

            internal void Cancel()
            {
                if (view.drag != this) return;
                view.drag = null;
                moving = false;
                hover?.RemoveFromClassList("rune-drop");
                hover = null;
                Visible(view.ghost, false);
                if (target.HasPointerCapture(pointer)) target.ReleasePointer(pointer);
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            SetOpen(false);
            disposed = true;
            pulse.Pause();
            playback.Pause();
            foreach (var listener in listeners) listener.Button.clicked -= listener.Handler;
            body.contentViewport.UnregisterCallback<GeometryChangedEvent>(ResizeBody);
            relay.UnregisterValueChangedCallback(ChangeRelay);
            relay.formatListItemCallback = relay.formatSelectedValueCallback = null;
            foreach (var field in ingredients)
            {
                field.UnregisterValueChangedCallback(ChangeIngredient);
                field.formatListItemCallback = field.formatSelectedValueCallback = null;
            }
            ghost.RemoveFromHierarchy();
            targets.Clear();
            inventory.Clear();
            canvas.Clear();
            reactions.Clear();
            trace.Clear();
        }
    }
}
