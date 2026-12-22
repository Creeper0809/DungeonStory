using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // The same real instance is selected in the diagram, list and replacement command.
    internal sealed class GridEquipmentSlots : VisualElement
    {
        private readonly Action<string> choose;
        internal Action<string, string> ChooseVacant;
        private Button selectedVacant;
        internal void ClearVacant()
        {
            selectedVacant?.RemoveFromClassList("gear-selected");
            selectedVacant = null;
        }
        private readonly VisualElement board = new() { name = "gear-board" };
        private readonly VisualElement stage = new() { name = "gear-stage" };
        private readonly Label load = new() { name = "gear-load" };
        private readonly Label warmth = new() { name = "gear-warmth" };
        private readonly Label coverage = new() { name = "gear-protection" };
        private readonly Label nameplate = new() { name = "gear-name" };
        private readonly Label condition = new() { name = "gear-condition" };
        private readonly Button remove;
        private readonly Dictionary<string, Button> buttons = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Texture2D> icons = new(StringComparer.Ordinal);
        private readonly CharacterAppearanceCatalogSO.CompiledCatalog catalog;
        private IReadOnlyList<EquippedItemView> worn;
        private string selected, currentActor;
        internal string FirstSlot { get; private set; }
        private long mass = long.MinValue, capacity = -1;
        private double insulation = -1;
        internal const int Columns = 3;
        private const int Pitch = 40, Rows = 5, PageRows = 6;
        private readonly VisualElement navigation = new() { name = "gear-slot-pages" };
        private readonly List<(VisualElement view, int page)> cells = new();
        private readonly Label pageNumber = new();
        private readonly Button previous, next;
        private int page, pageCount;

        internal static bool IsCell(Vector2Int cell) =>
            cell.x >= 0 && cell.x < Columns && cell.y >= 0 && cell.y < Rows || cell == new Vector2Int(3, 4);

        internal GridEquipmentSlots(CharacterAppearanceCatalogSO.CompiledCatalog catalog, Action<string> choose,
            Action<string> unequip)
        {
            this.catalog = catalog; this.choose = choose;
            name = "equipment-slots";
            var stats = new VisualElement { name = "gear-stats" };
            void Stat(Label label, string key)
            {
                var row = new VisualElement();
                row.AddToClassList("gear-stat");
                row.Add(HudIcons.Image(key, 16));
                row.Add(label);
                stats.Add(row);
            }
            Stat(load, "bag"); Stat(warmth, "temperature"); Stat(coverage, "shield");
            warmth.tooltip = "착용 장비의 총 보온 수치";
            var detail = new VisualElement { name = "gear-detail" };
            detail.Add(nameplate); detail.Add(condition);
            remove = new Button(() => { if (selected != null) unequip(selected); }) { name = "gear-remove", text = "벗기" };
            detail.Add(remove);
            Add(stage); Add(stats); Add(detail); Add(board);
            board.pickingMode = PickingMode.Ignore;
            previous = new Button(() => Page(page - 1)) { name = "gear-slot-previous", text = "‹" };
            next = new Button(() => Page(page + 1)) { name = "gear-slot-next", text = "›" };
            navigation.Add(previous); navigation.Add(pageNumber); navigation.Add(next);
            Add(navigation);
        }

        internal void Reset()
        {
            board.Clear(); stage.Clear(); buttons.Clear(); cells.Clear();
            foreach (var icon in icons.Values) UnityEngine.Object.Destroy(icon);
            ClearVacant();
            icons.Clear(); worn = null; selected = null; FirstSlot = null;
        }

        internal void Show(CharacterRenderRigSO.CompiledRig rig, CharacterDrawPlan plan, CharacterAppearanceView look,
            ResidentBodySystem body, string actor, IReadOnlyList<EquippedItemView> loadout,
            IReadOnlyDictionary<string, EquipmentDefinition> definitions)
        {
            bool sameActor = currentActor == actor;
            currentActor = actor;
            Reset(); worn = loadout;
            stage.Add(CharacterPortraitView.Create(plan, 130));
            var occupied = new HashSet<Vector2Int>();
            var positions = new Dictionary<string, Vector2Int>(StringComparer.Ordinal);
            var reserved = new HashSet<string>(StringComparer.Ordinal);
            var order = new List<EquippedItemView>(loadout);
            order.Sort((a, b) => StringComparer.Ordinal.Compare(a.Instance, b.Instance));
            int height = Rows;
            Vector2Int Place(Vector2Int preferred)
            {
                if (preferred.x == Columns && occupied.Add(preferred)) return preferred;
                // Keep neighbours together even when several mounts or layers request the same cell.
                var best = new Vector2Int();
                long distance = long.MaxValue;
                for (int row = 0; row <= height; row++)
                    for (int col = 0; col < Columns; col++)
                    {
                        var candidate = new Vector2Int(col, row);
                        if (occupied.Contains(candidate)) continue;
                        long score = Math.Abs(col - preferred.x) + 2L * Math.Abs(row - preferred.y);
                        if (score >= distance) continue;
                        best = candidate; distance = score;
                    }
                occupied.Add(best);
                height = Math.Max(height, best.y + 1);
                return best;
            }

            bool Supports(string slot, EquipmentDefinition definition)
            {
                foreach (var mount in definition.Mounts)
                    if (body.HasAttachment(actor, slot, mount.Kind)) return true;
                return false;
            }
            string ExampleFor(string slot)
            {
                string example = null;
                foreach (var def in definitions.Values)
                    if (Supports(slot, def) && (example == null || string.CompareOrdinal(def.Item, example) < 0))
                        example = def.Item;
                return example;
            }
            void Empty(Vector2Int cell, string example, string label, string partSlot = null, string layer = null)
            {
                var empty = new Button { name = "gear-vacant-" + (partSlot ?? layer ?? example), tooltip = label + " · 장착할 장비 선택" };
                empty.clicked += () =>
                {
                    ChooseVacant?.Invoke(partSlot, layer);
                    ClearVacant();
                    selectedVacant = empty;
                    empty.AddToClassList("gear-selected");
                };
                empty.AddToClassList("gear-vacant");
                empty.Add(HudIcons.Image(HudIcons.Item(example), 24));
                PositionCell(empty, cell);
            }

            // A part-specific hint wins over a generic layer, e.g. two armours on different body parts.
            void Part(string slot, Vector2Int preferred, string example)
            {
                if (reserved.Contains(slot) || !body.TryReadPart(actor, slot, out var part) || part.Missing) return;
                if (preferred.x < 0 || preferred.y < 0) preferred = new Vector2Int(1, Rows - 1);
                reserved.Add(slot);
                bool mounted = false;
                foreach (var item in order)
                    foreach (var binding in item.Bindings)
                    {
                        if (binding.Slot != slot) continue;
                        mounted = true;
                        if (!positions.ContainsKey(item.Instance))
                        {
                            FirstSlot ??= item.Instance;
                            positions.Add(item.Instance, Place(preferred));
                        }
                        break;
                    }
                if (mounted) return;
                example ??= ExampleFor(slot);
                if (example != null && definitions.TryGetValue(example, out var def) && Supports(slot, def))
                    Empty(Place(preferred), example, part.Label, slot);
            }
            foreach (var hint in rig.PartPositions) Part(hint.slot, hint.cell, hint.example);
            foreach (var hint in rig.EquipmentCells)
                if (hint.slot != null) Part(hint.slot, hint.cell, hint.emptyIcon);

            var covered = new HashSet<string>(reserved, StringComparer.Ordinal);
            foreach (var hint in rig.EquipmentCells)
            {
                if (hint.layer == null) continue;
                bool placed = false;
                foreach (var item in order)
                {
                    if (item.Definition.Layer.Id != hint.layer || positions.ContainsKey(item.Instance)) continue;
                    FirstSlot ??= item.Instance;
                    positions.Add(item.Instance, Place(hint.cell));
                    placed = true; break;
                }
                if (hint.emptyIcon == null || !definitions.TryGetValue(hint.emptyIcon, out var example)) continue;
                bool available = false;
                for (int i = 0; i < body.GetPartCount(actor); i++)
                {
                    if (!body.TryReadPart(actor, i, out var part) || part.Missing || reserved.Contains(part.Id) ||
                        !Supports(part.Id, example)) continue;
                    available = true;
                    covered.Add(part.Id);
                }
                if (!placed && available) Empty(Place(hint.cell), hint.emptyIcon, hint.label, layer: hint.layer);
            }

            // A new attachment with no authored position still gets a slot when compatible gear exists.
            for (int i = 0; i < body.GetPartCount(actor); i++)
            {
                if (!body.TryReadPart(actor, i, out var part) || part.Missing || covered.Contains(part.Id)) continue;
                string example = ExampleFor(part.Id);
                if (example != null) Part(part.Id, new Vector2Int(1, Rows - 1), example);
            }
            foreach (var item in order)
            {
                if (!positions.TryGetValue(item.Instance, out var cell))
                {
                    var near = new Vector2Int(1, Rows - 1);
                    foreach (var hint in rig.EquipmentCells)
                        if (hint.layer == item.Definition.Layer.Id) { near = hint.cell; break; }
                    cell = Place(near);
                }
                string id = item.Instance;
                var slot = new Button(() => choose(id)) { name = "gear-slot-" + id };
                slot.AddToClassList("gear-slot");
                slot.tooltip = item.Definition.Label + "  " + item.Condition.ToString("P0") + "\n" + item.Definition.Layer.Label;
                foreach (var binding in item.Bindings)
                    if (body.TryReadPart(actor, binding.Slot, out var part)) slot.tooltip += "  " + part.Label;
                if (!item.Usable) slot.tooltip += "\n" + item.UnusableReason;
                slot.Add(Icon(item, look));
                var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                bar.AddToClassList("gear-durability");
                bar.style.width = Length.Percent((float)(100 * item.Condition));
                bar.EnableInClassList("gear-worn", !item.Usable || item.Condition < .3);
                slot.Add(bar);
                PositionCell(slot, cell);
                buttons.Add(id, slot);
            }
            style.height = Math.Min(PageRows, height) * Pitch;
            pageCount = (height + PageRows - 1) / PageRows;
            Page(sameActor ? page : 0);
        }

        private void Page(int target)
        {
            page = Mathf.Clamp(target, 0, Math.Max(0, pageCount - 1));
            navigation.style.display = pageCount > 1 ? DisplayStyle.Flex : DisplayStyle.None;
            previous.SetEnabled(page > 0); next.SetEnabled(page + 1 < pageCount);
            pageNumber.text = $"{page + 1}/{pageCount}";
            foreach (var cell in cells)
                cell.view.style.display = cell.page < 0 || cell.page == page ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void PositionCell(VisualElement cell, Vector2Int at)
        {
            bool besidePortrait = at.x == Columns;
            cell.style.position = Position.Absolute;
            cell.style.left = besidePortrait ? 164 : 5 + at.x * Pitch;
            if (besidePortrait) cell.style.bottom = 2;
            else cell.style.top = 2 + at.y % PageRows * Pitch;
            cells.Add((cell, besidePortrait ? -1 : at.y / PageRows));
            board.Add(cell);
        }

        private VisualElement Icon(EquippedItemView item, CharacterAppearanceView look)
        {
            if (HudIcons.TryWornIcon(item.Definition.Item, out var dedicated)) return HudIcons.Image(dedicated, 28);
            if (!string.IsNullOrEmpty(look.Form))
            {
                var style = catalog.RequireStyle(look.Species, look.Form);
                var pixels = style.Compose(new[] { item }, look.Dyes, 0, out _, out _, outfitOnly: true);
                int x0 = 128, y0 = 128, x1 = -1, y1 = -1;
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (pixels[i].a == 0) continue;
                    int x = i % 128, y = i / 128;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
                if (x1 >= x0)
                {
                    int width = x1 - x0 + 1, height = y1 - y0 + 1;
                    var cropped = new Color32[width * height];
                    for (int y = 0; y < height; y++) Array.Copy(pixels, (y0 + y) * 128 + x0, cropped, y * width, width);
                    var icon = new Texture2D(width, height, TextureFormat.RGBA32, false)
                    {
                        name = "Worn " + item.Definition.Label, hideFlags = HideFlags.HideAndDontSave,
                        filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
                    };
                    icon.SetPixels32(cropped); icon.Apply(false, true); icons.Add(item.Instance, icon);
                    return new Image { image = icon, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                }
            }
            return HudIcons.Image(HudIcons.Item(item.Definition.Item), 28);
        }

        internal void Select(string instance)
        {
            if (instance != null && instance != selected && buttons.TryGetValue(instance, out var chosen))
                foreach (var cell in cells)
                    if (cell.view == chosen && cell.page >= 0 && page != cell.page) Page(cell.page);
            if (instance != null) ClearVacant();
            selected = instance;
            foreach (var pair in buttons) pair.Value.EnableInClassList("gear-selected", pair.Key == instance);
            remove.style.display = instance == null ? DisplayStyle.None : DisplayStyle.Flex;
            nameplate.text = condition.text = coverage.text = "";
            nameplate.tooltip = condition.tooltip = coverage.tooltip = null;
            coverage.parent.style.display = DisplayStyle.None;
            if (worn == null) return;
            foreach (var item in worn)
            {
                if (item.Instance != selected) continue;
                nameplate.text = item.Definition.Label;
                nameplate.tooltip = condition.tooltip = buttons[selected].tooltip;
                condition.text = item.Usable ? $"내구도  {item.Condition:P0}" : "사용 불가";
                double protection = 1;
                foreach (var feature in item.Definition.Features) protection = feature.Protect(protection, item.Condition);
                if (protection < 1 && item.Usable)
                {
                    coverage.parent.style.display = DisplayStyle.Flex;
                    coverage.text = $"방호  {1 - protection:P0}";
                    coverage.tooltip = "선택한 장비가 덮는 부위의 피해 감소율";
                }
                break;
            }
        }

        internal void UpdateStats(GridWorld world, string actor)
        {
            bool known = world.Construction.Workforce.TryReadCarryLoad(actor, out long current, out long limit);
            if (!known) current = limit = -1;
            if (mass != current || capacity != limit)
            {
                mass = current; capacity = limit;
                load.text = known ? $"{mass / 1000d:0.##} / {capacity / 1000d:0.##} kg" : "무게 확인 불가";
                load.tooltip = "착용 장비를 포함한 휴대 무게 / 한도";
                load.EnableInClassList("gear-overload", mass > capacity);
            }
            double value = world.EquipmentQuery.ReadWarmth(actor);
            if (insulation == value) return;
            insulation = value;
            warmth.text = $"보온  {value:0.##}";
        }
    }
}
