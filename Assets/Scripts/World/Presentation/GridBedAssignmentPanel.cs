using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    internal sealed class GridBedAssignmentPanel
    {
        private readonly GridWorldBehaviour host;
        private readonly Func<string> selection;
        private readonly VisualElement panel, rows, picker;
        private readonly Label summary, count, error;
        private readonly DropdownField candidate;
        private readonly Button assign;
        private readonly List<string> assignedResidents = new();
        private GridWorld world;
        private string bed;
        private long placement, layout, assignments, roster;
        private bool ruined;
        internal bool IsSleepingPlace { get; private set; }
        internal string UserSummary => summary.text;

        internal GridBedAssignmentPanel(VisualElement toolbar, GridWorldBehaviour host, Func<string> selection)
        {
            this.host = host;
            this.selection = selection;
            summary = toolbar.Q<Label>("facility-bed-summary");
            panel = toolbar.Q("facility-bed-assignments");
            rows = panel.Q("facility-bed-occupants");
            count = panel.Q<Label>("facility-bed-count");
            error = panel.Q<Label>("facility-bed-error");
            picker = panel.Q("facility-bed-picker");
            candidate = picker.Q<DropdownField>("facility-sleep-resident");
            candidate.formatSelectedValueCallback = candidate.formatListItemCallback = CandidateLabel;
            assign = picker.Q<Button>("facility-sleep-assign");
            assign.clicked += Assign;
        }

        internal void Refresh(in FacilitySnapshot facility)
        {
            var current = host.World;
            var residents = current.Residents;
            bool changed = world != current || bed != facility.Id || placement != facility.PlacementRevision;
            if (!changed && layout == current.Facilities.LayoutRevision && ruined == facility.Ruined &&
                assignments == residents.SleepingAssignmentRevision && roster == residents.WorkSettingsRevision) return;
            world = current;
            bed = facility.Id;
            placement = facility.PlacementRevision;
            layout = current.Facilities.LayoutRevision;
            ruined = facility.Ruined;
            roster = residents.WorkSettingsRevision;
            IsSleepingPlace = residents.TryReadSleepingPlace(bed, assignedResidents, out int capacity);
            assignments = residents.SleepingAssignmentRevision;
            summary.style.display = panel.style.display = IsSleepingPlace ? DisplayStyle.Flex : DisplayStyle.None;
            if (!IsSleepingPlace) return;

            SetError(null);
            count.text = $"잠자리 배정   {assignedResidents.Count} / {capacity}";
            rows.Clear();
            var names = new List<string>(assignedResidents.Count);
            foreach (string id in assignedResidents)
            {
                var row = new VisualElement();
                row.AddToClassList("bed-assignment-row");
                var name = new Label(GridDisplayNames.Character(world, id)) { enableRichText = false };
                names.Add(name.text);
                row.Add(name);
                var clear = new Button(() => Change(id, true)) { text = "해제", name = "facility-sleep-clear-" + id };
                clear.AddToClassList("hud-owned");
                row.Add(clear);
                rows.Add(row);
            }

            summary.text = names.Count == 0 ? "주인 없음" : string.Join(", ", names) + " 사용 중";
            bool available = !ruined && assignedResidents.Count < capacity;
            picker.style.display = available ? DisplayStyle.Flex : DisplayStyle.None;
            if (!available) return;
            var choices = new List<string>();
            string unassigned = null;
            foreach (string id in residents.EnrolledResidents)
            {
                if (!residents.TryReadAllegiance(id, out var allegiance) || allegiance != CharacterAllegiance.Ally) continue;
                string place = residents.ReadAssignedSleepingPlace(id);
                if (place == bed) continue;
                if (place == null) unassigned ??= id;
                choices.Add(id);
            }
            string keep = !changed && choices.Contains(candidate.value) ? candidate.value : null;
            candidate.choices = choices;
            candidate.SetValueWithoutNotify(keep ?? unassigned ?? (choices.Count > 0 ? choices[0] : null));
            candidate.SetEnabled(choices.Count > 0);
            assign.SetEnabled(choices.Count > 0);
        }

        private string CandidateLabel(string id)
        {
            if (world == null || string.IsNullOrEmpty(id)) return "주민 없음";
            string name = GridDisplayNames.Character(world, id);
            string previous = world.Residents.ReadAssignedSleepingPlace(id);
            return previous == null ? name : $"{name}  ({GridDisplayNames.Place(host, previous)})";
        }

        private void Assign() => Change(candidate.value, false);

        private void Change(string id, bool release)
        {
            if (world == null || host.World != world || selection() != bed ||
                !world.Facilities.TryGetSnapshot(bed, out var facility) || facility.PlacementRevision != placement) return;
            if (release ? world.Residents.ReadAssignedSleepingPlace(id) != bed :
                facility.Ruined || !candidate.choices.Contains(id) || roster != world.Residents.WorkSettingsRevision)
            {
                Refresh(facility);
                return;
            }
            bool ok = world.Residents.TryAssignSleepingPlace(id, release ? null : bed, out string reason);
            Refresh(facility);
            if (!ok) SetError(reason);
        }

        private void SetError(string reason)
        {
            error.text = reason ?? string.Empty;
            error.style.display = string.IsNullOrEmpty(reason) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        internal void Hide()
        {
            if (world == null) return;
            world = null;
            bed = null;
            IsSleepingPlace = false;
            summary.style.display = panel.style.display = DisplayStyle.None;
        }

        internal void Unbind()
        {
            Hide();
            rows.Clear();
            assign.clicked -= Assign;
            candidate.formatSelectedValueCallback = null;
            candidate.formatListItemCallback = null;
        }
    }
}
