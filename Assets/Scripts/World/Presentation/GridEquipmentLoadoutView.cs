using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridEquipmentLoadoutView : VisualElement, IDisposable
    {
        private readonly CharacterAppearanceComposer appearance;
        private readonly CharacterAppearanceCatalogSO.CompiledCatalog catalog;
        private readonly Action selectionChanged;
        private readonly Action<string> unequip;
        private readonly VisualElement figure = new() { name = "equipment-figure" };
        private readonly ScrollView items = new(ScrollViewMode.Vertical) { name = "equipment-list",
            horizontalScrollerVisibility = ScrollerVisibility.Hidden };
        private readonly Dictionary<string, (VisualElement row, Button remove, Label detail)> rows = new(StringComparer.Ordinal);
        private readonly List<string> removedRows = new();
        private readonly List<(string slot, Button button, List<string> items)> slots = new();
        private readonly List<(Vector2 start, Vector2 end)> links = new();
        private ResidentBodySystem bodies;
        private string actor;
        private long anatomy = -1;
        private ICharacterAppearance appearanceSource;
        private CharacterAppearanceView shownAppearance;
        private IReadOnlyList<EquippedItemView> shown;
        internal string SelectedInstance { get; private set; }

        internal GridEquipmentLoadoutView(CharacterAppearanceCatalogSO source, Action selectionChanged, Action<string> unequip)
        {
            name = "equipment-loadout";
            catalog = source.Compile();
            appearance = new CharacterAppearanceComposer(source);
            this.selectionChanged = selectionChanged; this.unequip = unequip;
            figure.generateVisualContent += DrawLinks;
            Add(figure); Add(items);
        }

        internal void Refresh(string id, ResidentBodySystem body, IReadOnlyList<EquippedItemView> loadout, ICharacterAppearance source)
        {
            source.TryRead(id, out var visual);
            long revision = body.AttachmentRevision(id);
            if (actor == id && ReferenceEquals(bodies, body) && ReferenceEquals(appearanceSource, source) &&
                ReferenceEquals(shown, loadout) && anatomy == revision && shownAppearance.Revision == visual.Revision &&
                shownAppearance.Species == visual.Species && shownAppearance.Form == visual.Form) return;
            if (actor != id || !ReferenceEquals(bodies, body))
            {
                if (actor != null) appearance.Release(actor);
                SelectedInstance = null;
            }
            actor = id; bodies = body; shown = loadout; anatomy = revision;
            appearanceSource = source; shownAppearance = visual;
            var rig = catalog.RequireRig(body.ReadBodyPlan(id));
            var plan = appearance.GetPlan(id, rig.BodyId, loadout, HasPart, revision, visual);
            BuildFigure(rig, plan, loadout);
            BuildList(rig.BodyId, loadout);
            if (SelectedInstance == null || !rows.ContainsKey(SelectedInstance))
                SelectedInstance = loadout.Count > 0 ? loadout[0].Instance : null;
            ApplySelection();
        }

        private bool HasPart(string id, string slot) => bodies.TryReadPart(id, slot, out var part) && !part.Missing;
        internal void Reset() { appearance.Reset(); actor = null; bodies = null; shown = null; appearanceSource = null; }
        public void Dispose() => appearance.Dispose();

        private void BuildFigure(CharacterRenderRigSO.CompiledRig rig, CharacterDrawPlan plan, IReadOnlyList<EquippedItemView> loadout)
        {
            figure.Clear(); slots.Clear(); links.Clear();
            const int portraitSize = 110;
            var portrait = CharacterPortraitView.Create(plan, portraitSize);
            portrait.style.position = Position.Absolute; portrait.style.left = 85; portrait.style.top = 10;
            figure.Add(portrait);
            var points = new Dictionary<string, Vector2>(StringComparer.Ordinal);
            foreach (var piece in rig.Pieces) points.TryAdd(piece.Slot, piece.Position);
            foreach (var item in loadout)
                foreach (var binding in item.Bindings)
                    if (!points.ContainsKey(binding.Slot)) points.Add(binding.Slot, rig.RequireAnchor(binding.Slot, item.Definition.Id));
            var ordered = new List<KeyValuePair<string, Vector2>>(points);
            ordered.Sort((a, b) => { int y = b.Value.y.CompareTo(a.Value.y); return y != 0 ? y : StringComparer.Ordinal.Compare(a.Key, b.Key); });
            int left = 0, right = 0;
            foreach (var point in ordered)
            {
                if (!bodies.TryReadPart(actor, point.Key, out var part)) continue;
                var mounted = new List<string>();
                foreach (var item in loadout)
                    foreach (var binding in item.Bindings)
                        if (binding.Slot == point.Key) { mounted.Add(item.Instance); break; }
                bool onLeft = point.Value.x < 0 || point.Value.x == 0 && left <= right;
                int index = onLeft ? left++ : right++;
                float x = onLeft ? 0 : 204, y = 5 + index * 28;
                var button = new Button(() => SelectSlot(mounted)) { name = "equipment-slot-" + point.Key,
                    text = part.Label + (mounted.Count == 0 ? "" : " " + mounted.Count) };
                button.AddToClassList("equipment-slot");
                button.style.left = x; button.style.top = y;
                button.SetEnabled(mounted.Count > 0);
                button.tooltip = part.Missing ? "신체 부위가 없습니다." : part.Label;
                slots.Add((point.Key, button, mounted)); figure.Add(button);
                links.Add((new Vector2(onLeft ? 76 : 204, y + 13), new Vector2(85, 10) + CharacterPortraitView.Project(plan, portraitSize, point.Value)));
            }
            figure.style.height = Mathf.Max(120, Mathf.Max(left, right) * 28 + 8);
            figure.MarkDirtyRepaint();
        }

        private void BuildList(string body, IReadOnlyList<EquippedItemView> loadout)
        {
            removedRows.Clear();
            foreach (string instance in rows.Keys)
            {
                bool present = false;
                foreach (var item in loadout) if (item.Instance == instance) { present = true; break; }
                if (!present) removedRows.Add(instance);
            }
            foreach (string instance in removedRows) { rows[instance].row.RemoveFromHierarchy(); rows.Remove(instance); }
            var empty = items.Q<Label>("equipment-empty");
            if (loadout.Count == 0)
            { if (empty == null) items.Add(new Label("착용한 장비 없음") { name = "equipment-empty" }); return; }
            empty?.RemoveFromHierarchy();
            var ordered = new List<EquippedItemView>(loadout);
            ordered.Sort((a, b) => { int order = a.Definition.Layer.Order.CompareTo(b.Definition.Layer.Order); return order != 0 ? order : StringComparer.Ordinal.Compare(a.Instance, b.Instance); });
            int index = 0;
            foreach (var item in ordered)
            {
                string instance = item.Instance;
                string description = $"{item.Definition.Layer.Label} · {item.Condition:P0}" + (item.Usable ? "" : " · 사용 불가");
                if (rows.TryGetValue(instance, out var retained))
                {
                    retained.detail.text = description;
                    retained.row.Q<Button>().tooltip = description + (string.IsNullOrEmpty(item.UnusableReason) ? "" : "\n" + item.UnusableReason);
                    if (items.contentContainer.IndexOf(retained.row) != index) items.Insert(index, retained.row);
                    index++;
                    continue;
                }
                var row = new VisualElement(); row.AddToClassList("equipment-item-row");
                var choose = new Button(() => Select(instance)) { name = "equipment-item-" + instance, tooltip = item.UnusableReason };
                choose.AddToClassList("equipment-item-select");
                var art = catalog.RequireAppearance(body, item.Definition.Id);
                if (art.Count > 0)
                {
                    var icon = new Image { sprite = art[0].Sprite, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                    icon.AddToClassList("equipment-item-icon"); choose.Add(icon);
                }
                var labels = new VisualElement { pickingMode = PickingMode.Ignore }; labels.AddToClassList("equipment-item-labels");
                labels.Add(new Label(item.Definition.Label) { pickingMode = PickingMode.Ignore });
                var detail = new Label(description) { pickingMode = PickingMode.Ignore };
                detail.AddToClassList("equipment-item-detail"); labels.Add(detail); choose.Add(labels);
                choose.tooltip = detail.text + (string.IsNullOrEmpty(item.UnusableReason) ? "" : "\n" + item.UnusableReason);
                var remove = new Button(() => unequip(instance)) { text = "벗기" };
                remove.AddToClassList("equipment-item-remove");
                row.Add(choose); row.Add(remove); items.Insert(index++, row); rows.Add(instance, (row, remove, detail));
            }
        }

        private void SelectSlot(List<string> mounted)
        {
            if (mounted.Count == 0) return;
            int current = mounted.IndexOf(SelectedInstance);
            Select(mounted[(current + 1) % mounted.Count]);
            if (rows.TryGetValue(SelectedInstance, out var row)) items.ScrollTo(row.row);
        }

        private void Select(string instance)
        {
            if (!rows.ContainsKey(instance)) return;
            SelectedInstance = instance; ApplySelection(); selectionChanged();
        }

        private void ApplySelection()
        {
            foreach (var pair in rows)
            {
                bool selected = pair.Key == SelectedInstance;
                pair.Value.row.EnableInClassList("equipment-selected", selected);
                pair.Value.remove.name = selected ? "equipment-unequip" : "equipment-remove-" + pair.Key;
                pair.Value.remove.style.visibility = selected ? Visibility.Visible : Visibility.Hidden;
                pair.Value.detail.style.display = selected ? DisplayStyle.Flex : DisplayStyle.None;
            }
            foreach (var slot in slots) slot.button.EnableInClassList("equipment-selected", SelectedInstance != null && slot.items.Contains(SelectedInstance));
        }

        private void DrawLinks(MeshGenerationContext context)
        {
            var pen = context.painter2D; pen.strokeColor = new Color(.35f, .39f, .37f); pen.lineWidth = 1;
            foreach (var link in links) { pen.BeginPath(); pen.MoveTo(link.start); pen.LineTo(link.end); pen.Stroke(); }
        }
    }
}
