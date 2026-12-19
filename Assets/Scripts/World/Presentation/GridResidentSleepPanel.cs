using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridResidentSleepPanel
    {
        private readonly Foldout panel;
        private readonly Label status;
        private readonly DropdownField choice;
        private readonly Button assign, clear;
        private readonly Label pregnancy;
        private readonly DropdownField otherResident;
        private readonly Label relationshipHistory;
        private readonly List<string> others = new();
        private long rosterRevision = -1;
        private (string other, long nights, bool affair, double chance, bool fertile)? displayedRelationship;
        private (string stage, int percent)? displayedHealth;
        private readonly List<string> places = new();
        private GridWorld world;
        private readonly GridWorldBehaviour host;
        private string selected, shownAssignment;
        private long layout = -1;
        private double? shownBonus, shownPenalty;
        private readonly VisualElement keepsakes = new() { name = "resident-bedside-keepsakes" };
        private readonly VisualElement keepsakeHeader = new() { name = "resident-keepsake-header" };
        private readonly VisualElement keepsakePager = new() { name = "resident-keepsake-pager" };
        private readonly Label keepsakeTitle = new() { name = "resident-keepsake-title", enableRichText = false };
        private readonly Label keepsakePage = new() { name = "resident-keepsake-page" };
        private readonly Label keepsakeMessage = new() { name = "resident-keepsake-message", enableRichText = false };
        private readonly Button previousSlot, nextSlot;
        private int slotIndex;
        private string keepsakeBed, keepsakeResident;
        private long keepsakeRevision = -1;

        internal GridResidentSleepPanel(VisualElement toolbar, GridWorldBehaviour host)
        {
            this.host = host;
            panel = toolbar.Q<Foldout>("resident-sleep");
            status = panel.Q<Label>("resident-sleep-status");
            choice = panel.Q<DropdownField>("resident-sleep-place");
            choice.formatListItemCallback = PlaceLabel;
            choice.formatSelectedValueCallback = PlaceLabel;
            assign = panel.Q<Button>("facility-sleep-assign");
            clear = panel.Q<Button>("facility-sleep-clear");
            pregnancy = panel.Q<Label>("resident-pregnancy");
            otherResident = panel.Q<DropdownField>("resident-romance-other");
            otherResident.formatListItemCallback = otherResident.formatSelectedValueCallback = id => GridDisplayNames.Character(world, id);
            relationshipHistory = panel.Q<Label>("resident-romance-history");
            otherResident.parent.AddToClassList("social-relationship");
            previousSlot = new Button(() => ShowSlot(slotIndex - 1)) { name = "resident-keepsake-previous", text = "‹", tooltip = "이전 소품 자리" };
            nextSlot = new Button(() => ShowSlot(slotIndex + 1)) { name = "resident-keepsake-next", text = "›", tooltip = "다음 소품 자리" };
            previousSlot.AddToClassList("hud-owned");
            nextSlot.AddToClassList("hud-owned");
            keepsakePager.Add(previousSlot);
            keepsakePager.Add(keepsakePage);
            keepsakePager.Add(nextSlot);
            keepsakeHeader.Add(keepsakeTitle);
            keepsakeHeader.Add(keepsakePager);
            panel.Add(keepsakeHeader);
            panel.Add(keepsakes);
            keepsakeMessage.AddToClassList("status");
            panel.Add(keepsakeMessage);
            panel.style.display = DisplayStyle.None;
        }

        internal void Refresh(GridWorld current, string resident)
        {
            if (world != current) { world = current; layout = rosterRevision = keepsakeRevision = -1; selected = null; panel.style.display = DisplayStyle.None; }
            if (resident == null || !world.Residents.TryReadAllegiance(resident, out var allegiance) ||
                allegiance != CharacterAllegiance.Ally)
            {
                if (selected != null) panel.style.display = DisplayStyle.None;
                selected = null;
                layout = -1;
                return;
            }
            bool changed = selected != resident;
            if (changed)
            {
                selected = resident;
                keepsakeResident = null;
                displayedHealth = null;
                displayedRelationship = null;
                otherResident.SetValueWithoutNotify(null);
                rosterRevision = -1;
                panel.text = "잠자리 · 가족";
                panel.style.display = DisplayStyle.Flex;
            }
            if (!panel.value) { layout = -1; return; }

            string assigned = world.Residents.ReadAssignedSleepingPlace(resident);
            bool rebuild = layout != world.Facilities.LayoutRevision;
            if (rebuild)
            {
                layout = world.Facilities.LayoutRevision;
                world.Residents.ReadSleepingPlaces(places);
                GridSandboxTools.SetChoices(choice, places);
                choice.SetEnabled(places.Count != 0);
                assign.SetEnabled(places.Count != 0);
            }
            if (assigned != shownAssignment || changed || rebuild)
            {
                if (assigned != null) choice.SetValueWithoutNotify(assigned);
                clear.SetEnabled(assigned != null);
            }
            bool active = world.Residents.TryRead(resident, out var state);
            double? currentBonus = active ? state.SharedRestMoodBonus : null;
            double? currentPenalty = active ? state.UncomfortableRestPenalty : null;
            if (changed || rebuild || assigned != shownAssignment || shownBonus != currentBonus || shownPenalty != currentPenalty)
            {
                shownAssignment = assigned;
                shownBonus = currentBonus;
                shownPenalty = currentPenalty;
                string bed = assigned == null ? "미배정" : PlaceLabel(assigned);
                string bonus = currentBonus > 0 ? $"  ·  함께 잔 기분 +{currentBonus.Value * 100:0.#}" : "";
                string discomfort = currentPenalty > 0 ? $"  ·  불편한 동침 −{currentPenalty.Value * 100:0.#}" : "";
                status.text = $"잠자리 · {bed}{bonus}{discomfort}";
            }
            RefreshReproductiveHealth(resident);
            RefreshRelationship(resident, changed);
            RefreshKeepsakes(resident, assigned);
        }

        private void RefreshKeepsakes(string resident, string bed)
        {
            if (keepsakeResident == resident && keepsakeBed == bed && keepsakeRevision == world.Facilities.FurnishingRevision) return;
            if (keepsakeBed != bed || keepsakeResident != resident) slotIndex = 0;
            keepsakeResident = resident; keepsakeBed = bed; keepsakeRevision = world.Facilities.FurnishingRevision;
            keepsakes.Clear();
            keepsakeHeader.style.display = DisplayStyle.None;
            SetKeepsakeMessage("");
            if (bed == null || !world.Facilities.TryGetSnapshot(bed, out var facility) || facility.Definition.Furnishing == null) return;
            var applied = world.Facilities.ReadAttachments(bed);
            foreach (var slot in facility.Definition.Furnishing.Slots)
            {
                if (slot.Ownership != AttachmentOwnershipScope.AssignedResident) continue;
                FacilityAttachmentView state = default;
                foreach (var value in applied) if (value.SlotId == slot.Id) { state = value; break; }
                string owner = state.Requester == null ? "빈 자리" : GridDisplayNames.Character(world, state.Requester);
                string item = state.AppliedItem ?? state.DesiredItem;
                var row = new VisualElement();
                row.AddToClassList("keepsake-row");
                row.userData = $"개인 소품 · {owner}" + (item == null ? "" : " · " + host.Definition.ItemDisplayName(item) + (state.Pending ? " 도착 대기" : ""));
                keepsakes.Add(row);
                var ids = new List<string>(); var labels = new List<string>();
                foreach (string allowed in slot.AllowedItems)
                    if (world.Facilities.AcceptsCountedItem(allowed)) { ids.Add(allowed); labels.Add(host.Definition.ItemDisplayName(allowed)); }
                var selection = new DropdownField("개인 소품", labels, labels.Count == 0 ? -1 : 0) { name = "resident-keepsake-item-" + slot.Id };
                bool mine = state.Requester == null || state.Requester == resident;
                selection.SetEnabled(mine && !facility.Ruined && ids.Count > 0); row.Add(selection);
                string slotId = slot.Id;
                var request = new Button(() =>
                {
                    if (world != host.World || selected != resident || selection.index < 0 || selection.index >= ids.Count) return;
                    SetKeepsakeMessage(world.TryRequestPersonalBedsideItem(resident, slotId, ids[selection.index], out var reason) ? "" : reason);
                }) { text = "소품 요청", name = "resident-keepsake-apply-" + slotId };
                request.SetEnabled(mine && !facility.Ruined && ids.Count > 0); row.Add(request);
                var cancel = new Button(() => ClearKeepsake(resident, slotId, true)) { text = "요청 취소", name = "resident-keepsake-cancel-" + slotId };
                cancel.SetEnabled(state.Requester == resident && state.Pending); row.Add(cancel);
                var remove = new Button(() => ClearKeepsake(resident, slotId, false)) { text = "소품 제거", name = "resident-keepsake-remove-" + slotId };
                remove.SetEnabled(state.Requester == resident && state.AppliedItem != null); row.Add(remove);
            }
            if (keepsakes.childCount == 0) return;
            keepsakeHeader.style.display = DisplayStyle.Flex;
            keepsakePager.style.display = keepsakes.childCount > 1 ? DisplayStyle.Flex : DisplayStyle.None;
            ShowSlot(System.Math.Min(slotIndex, keepsakes.childCount - 1));
        }

        private void ShowSlot(int index)
        {
            if (index < 0 || index >= keepsakes.childCount) return;
            slotIndex = index;
            for (int i = 0; i < keepsakes.childCount; i++)
                keepsakes[i].style.display = i == index ? DisplayStyle.Flex : DisplayStyle.None;
            keepsakeTitle.text = (string)keepsakes[index].userData;
            keepsakePage.text = $"{index + 1}/{keepsakes.childCount}";
            previousSlot.SetEnabled(index > 0);
            nextSlot.SetEnabled(index + 1 < keepsakes.childCount);
            SetKeepsakeMessage("");
        }

        private void SetKeepsakeMessage(string message)
        {
            keepsakeMessage.text = message;
            keepsakeMessage.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void ClearKeepsake(string resident, string slot, bool pendingOnly)
        {
            if (world != host.World || selected != resident) return;
            SetKeepsakeMessage(world.TryClearPersonalBedsideItem(resident, slot, pendingOnly, out var reason) ? "" : reason);
        }

        private void RefreshRelationship(string resident, bool changed)
        {
            var residents = world.Residents;
            if (rosterRevision != residents.WorkSettingsRevision)
            {
                rosterRevision = residents.WorkSettingsRevision;
                others.Clear();
                foreach (string id in residents.EnrolledResidents)
                    if (id != resident) others.Add(id);
                others.Sort(System.StringComparer.Ordinal);
                string previous = otherResident.value;
                otherResident.choices = others;
                if (changed || !others.Contains(previous))
                {
                    residents.TryReadPartnership(resident, out var partner, out _);
                    otherResident.SetValueWithoutNotify(others.Contains(partner) ? partner : null);
                }
                otherResident.SetEnabled(others.Count != 0);
            }
            string other = otherResident.value;
            relationshipHistory.style.display = string.IsNullOrEmpty(other) ? DisplayStyle.None : DisplayStyle.Flex;
            if (string.IsNullOrEmpty(other))
            {
                displayedRelationship = null;
                relationshipHistory.text = "";
                return;
            }
            var record = residents.ReadIntimacy(resident, other);
            bool fertile = world.Bodies.CanConceiveTogether(resident, other);
            var next = (other, (long)record.SharedNights, record.HasAffair, (double)record.NextAffairChance, fertile);
            if (displayedRelationship == next) return;
            displayedRelationship = next;
            string affair = record.HasAffair ? "외도 관계" : "외도 관계 없음";
            string chance = !record.HasAffair && record.SharedNights > 0 && record.NextAffairChance > 0
                ? $" · 외도 가능성 {record.NextAffairChance:P0}" : "";
            string eligibility = fertile ? "현재 임신 가능" : "현재 임신 불가";
            relationshipHistory.text = $"함께 잔 횟수 {record.SharedNights}회 · {affair}{chance} · {eligibility}";
        }

        private void RefreshReproductiveHealth(string resident)
        {
            bool pregnant = world.Bodies.TryReadPregnancy(resident, out var gestation);
            string stage = pregnant ? gestation.Stage : null;
            int percent = pregnant ? UnityEngine.Mathf.RoundToInt((float)(gestation.Progress * 100)) : 0;
            var next = (stage, percent);
            if (displayedHealth == next) return;
            displayedHealth = next;
            pregnancy.style.display = pregnant ? DisplayStyle.Flex : DisplayStyle.None;
            if (pregnant) pregnancy.text = $"임신 · {stage} · {percent}%";
        }

        internal string Assign(GridWorld current, string resident, bool release)
        {
            if (current != world || resident == null || resident != selected) return "주민을 다시 선택하세요.";
            string place = release ? null : choice.value;
            if (!release && string.IsNullOrEmpty(place)) return "배정할 수면 시설을 선택하세요.";
            if (!current.Residents.TryAssignSleepingPlace(resident, place, out var reason)) return reason;
            return string.Empty;
        }

        private string PlaceLabel(string id) => GridDisplayNames.Place(host, id);

        internal void Unbind()
        {
            keepsakeHeader.RemoveFromHierarchy();
            keepsakes.RemoveFromHierarchy();
            keepsakeMessage.RemoveFromHierarchy();
            choice.formatListItemCallback = null;
            choice.formatSelectedValueCallback = null;
            otherResident.formatListItemCallback = otherResident.formatSelectedValueCallback = null;
        }
    }
}
