using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridFurnishingPanel
    {
        private sealed class SlotRow
        {
            internal string Id;
            internal readonly List<string> Items = new();
            internal Label State;
            internal DropdownField Choice;
            internal Button Apply, Remove, Cancel;
        }
        private readonly GridWorldBehaviour host;
        private readonly VisualElement anchor, panel, body;
        private readonly Label message;
        private readonly List<SlotRow> rows = new();
        private GridWorld world;
        private string facility;
        private long placement, shownRevision = -1;
        private bool shownRuined;
        internal GridFurnishingPanel(GridWorldBehaviour host, VisualElement root)
        {
            this.host = host;
            anchor = root.Q("cooling-settings");
            panel = new VisualElement { name = "furnishing-settings" };
            panel.Add(new Label("가구 장식") { name = "furnishing-title" });
            body = new VisualElement(); panel.Add(body);
            message = new Label { name = "furnishing-message" }; message.AddToClassList("status"); panel.Add(message);
        }
        private string ItemLabel(string item) => item == null ? "없음" : host.Definition.ItemDisplayName(item);
        private bool CurrentSelection => world != null && ReferenceEquals(host.World, world);
        private void Request(SlotRow row)
        {
            if (!CurrentSelection || row.Choice.index < 0 || row.Choice.index >= row.Items.Count) return;
            message.text = world.Facilities.TryRequestAttachment(facility, row.Id, row.Items[row.Choice.index], out var reason)
                ? string.Empty : reason;
        }
        private void Remove(SlotRow row)
        {
            if (!CurrentSelection) return;
            message.text = world.Facilities.TryRemoveAttachment(facility, row.Id)
                ? string.Empty : "해제할 장식이 없습니다.";
        }
        private void Cancel(SlotRow row)
        {
            if (!CurrentSelection) return;
            message.text = world.Facilities.TryCancelAttachment(facility, row.Id) ? string.Empty : "취소할 설치 요청이 없습니다.";
        }
        private void BuildRows(FacilityDefinition definition)
        {
            foreach (var slot in definition.Furnishing.Slots)
            {
                if (slot.Ownership == AttachmentOwnershipScope.AssignedResident) continue;
                var row = new SlotRow { Id = slot.Id };
                var block = new VisualElement();
                row.State = new Label { name = "furnishing-status-" + slot.Id }; row.State.AddToClassList("status"); block.Add(row.State);
                var tools = new VisualElement(); tools.AddToClassList("tools"); block.Add(tools);
                var labels = new List<string>();
                foreach (var item in slot.AllowedItems)
                    if (world.Facilities.AcceptsCountedItem(item)) { row.Items.Add(item); labels.Add(ItemLabel(item)); }
                row.Choice = new DropdownField("장식", labels, labels.Count == 0 ? -1 : 0) { name = "furnishing-item-" + slot.Id };
                row.Choice.AddToClassList("facility-type"); tools.Add(row.Choice);
                row.Apply = new Button(() => Request(row)) { text = "설치 요청", name = "furnishing-apply-" + slot.Id };
                row.Remove = new Button(() => Remove(row)) { text = "장식 해제", name = "furnishing-remove-" + slot.Id };
                row.Cancel = new Button(() => Cancel(row)) { text = "설치 취소", name = "furnishing-cancel-" + slot.Id };
                HudIcons.Apply(row.Apply, "plus", true, 14);
                HudIcons.Apply(row.Remove, "minus", true, 14);
                HudIcons.Apply(row.Cancel, "cancel", true, 14);
                tools.Add(row.Apply); tools.Add(row.Remove); tools.Add(row.Cancel);
                body.Add(block); rows.Add(row);
            }
        }
        internal void Refresh(GridWorld current, in FacilitySnapshot selected)
        {
            if (selected.Definition.Furnishing == null || selected.Definition.Furnishing.Slots.Count == 0) { Hide(); return; }
            if (!ReferenceEquals(world, current) || facility != selected.Id || placement != selected.PlacementRevision)
            {
                Hide(); world = current; facility = selected.Id; placement = selected.PlacementRevision;
                BuildRows(selected.Definition); message.text = "";
            }
            if (rows.Count == 0) { panel.RemoveFromHierarchy(); return; }
            if (panel.parent == null) anchor.parent.Insert(anchor.parent.IndexOf(anchor) + 1, panel);
            if (shownRevision == current.Facilities.FurnishingRevision && shownRuined == selected.Ruined) return;
            shownRevision = current.Facilities.FurnishingRevision; shownRuined = selected.Ruined;
            var attachments = current.Facilities.ReadAttachments(facility);
            foreach (var row in rows)
            {
                FacilityAttachmentView view = default;
                foreach (var state in attachments) if (state.SlotId == row.Id) { view = state; break; }
                row.State.text = view.Pending
                    ? $"{row.Id} · 설치됨 {ItemLabel(view.AppliedItem)} · {ItemLabel(view.DesiredItem)} 도착 대기"
                    : $"{row.Id} · 설치됨 {ItemLabel(view.AppliedItem)}";
                row.Apply.SetEnabled(!selected.Ruined && row.Items.Count > 0);
                row.Remove.SetEnabled(view.AppliedItem != null);
                row.Cancel.SetEnabled(view.Pending);
                row.Choice.SetEnabled(!selected.Ruined && row.Items.Count > 0);
                if (row.Items.Count == 0) row.State.text += " · 지원되는 수량형 장식이 없습니다.";
            }
        }
        internal void Hide()
        { panel.RemoveFromHierarchy(); body.Clear(); rows.Clear(); world = null; facility = null; shownRevision = -1; }
        internal void Unbind() => Hide();
    }
}
