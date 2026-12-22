using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using UnityEngine.UIElements;
namespace DungeonStory.World.Presentation
{
    internal sealed class GridDoorPanel
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement root, roster;
        private readonly DropdownField mode;
        private readonly Label error, legacy;
        private readonly VisualElement maintenance;
        private readonly Label health;
        private readonly Toggle automatic;
        private readonly Button repair;
        private readonly Dictionary<string, Toggle> rows = new(StringComparer.Ordinal);
        private BoundaryCoord? selected;
        internal bool HasIntegrity { get; private set; }
        private DungeonStory.World.Runtime.GridWorld world;
        internal GridDoorPanel(GridWorldBehaviour host, VisualElement toolbar)
        {
            this.host = host; root = toolbar.Q("door-settings"); roster = toolbar.Q("door-residents");
            mode = toolbar.Q<DropdownField>("door-admission"); error = toolbar.Q<Label>("door-error"); legacy = toolbar.Q<Label>("door-legacy");
            mode.choices = new List<string> { "모두 허용", "주민만", "지정 주민", "출입 금지" };
            mode.RegisterValueChangedCallback(ModeChanged);
            maintenance=new VisualElement{name="door-maintenance"};
            health=new Label{name="door-health"};automatic=new Toggle{name="door-auto-repair", text="자동 복구"};
            repair=new Button(RequestRepair){name="door-repair"};
            repair.AddToClassList("hud-owned");
            automatic.RegisterValueChangedCallback(AutomaticChanged);
            maintenance.Add(health);maintenance.Add(automatic);maintenance.Add(repair);root.Add(maintenance);
        }
        internal void Refresh(BoundaryCoord? edge)
        {
            if (!ReferenceEquals(world, host.World)) { world = host.World; selected = null; roster.Clear(); rows.Clear(); }
            if (!Nullable.Equals(selected, edge)) { selected = edge; error.text = string.Empty; }
            root.style.display = edge.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
            HasIntegrity = false;
            repair.style.display = DisplayStyle.None;
            if (!edge.HasValue) return;
            var door = host.World.Grid.GetBoundary(edge.Value);
            bool hasHealth=host.World.Construction.TryReadBoundaryIntegrity(edge.Value,out var integrity);
            HasIntegrity = hasHealth;
            bool broken=hasHealth && integrity.Broken;
            maintenance.style.display=hasHealth?DisplayStyle.Flex:DisplayStyle.None;
            if(hasHealth)
            {
                health.text=$"내구 {integrity.Health:0}/{integrity.MaximumHealth:0}";
                automatic.SetValueWithoutNotify(integrity.AutomaticRepair);
                var caption = broken ? "재건" : "수리";
                if (repair.ClassListContains("command-tile")) GridCommandTiles.SetLabel(repair, caption);
                else repair.text = caption;
                repair.style.display=integrity.Health<integrity.MaximumHealth?DisplayStyle.Flex:DisplayStyle.None;
                repair.SetEnabled(!host.World.Construction.TryGetBoundarySite(edge.Value,out _));
            }
            mode.style.display=broken?DisplayStyle.None:DisplayStyle.Flex;
            if(broken){legacy.style.display=roster.style.display=DisplayStyle.None;return;}
            if (door.Kind != BoundaryKind.OpenDoor && door.Kind != BoundaryKind.ClosedDoor)
            { root.style.display = DisplayStyle.None; selected = null; return; }
            mode.SetValueWithoutNotify(mode.choices[(int)door.Admission.Mode]);
            legacy.text = door.RequiredAccess != 0 ? "기존 통행 자격도 필요합니다." : string.Empty;
            legacy.style.display = door.RequiredAccess != 0 ? DisplayStyle.Flex : DisplayStyle.None;
            bool specified = door.Admission.Mode == DoorAdmissionMode.SelectedResidents;
            roster.style.display = specified ? DisplayStyle.Flex : DisplayStyle.None;
            if (!specified) return;
            foreach (var row in rows)
            {
                bool resident = host.World.Construction.Workforce.TryReadTraversalPolicy(row.Key, out var currentPolicy) && currentPolicy.ResidentId == row.Key;
                row.Value.style.display = resident ? DisplayStyle.Flex : DisplayStyle.None;
            }
            foreach (var worker in host.World.Construction.Workforce.WorkerSnapshots)
            {
                if (!host.World.Construction.Workforce.TryReadTraversalPolicy(worker.Id, out var policy) || policy.ResidentId != worker.Id) continue;
                if (!rows.TryGetValue(worker.Id, out var toggle))
                {
                    string id = worker.Id; toggle = new Toggle { name = "door-resident-" + id, userData = id };
                    toggle.AddToClassList("door-resident");
                    toggle.RegisterValueChangedCallback(evt => SetResident(id, evt.newValue));
                    rows.Add(id, toggle); roster.Add(toggle);
                }
                toggle.text = host.World.CharacterDisplayName(worker.Id);
                toggle.style.display = DisplayStyle.Flex;
                toggle.SetValueWithoutNotify(Contains(door.Admission.ResidentIds, worker.Id));
            }
        }
        private void ModeChanged(ChangeEvent<string> evt)
        {
            if (!selected.HasValue || mode.index < 0) return;
            Apply(new DoorAdmission((DoorAdmissionMode)mode.index));
        }
        private void AutomaticChanged(ChangeEvent<bool> evt)
        {
            if(!selected.HasValue)return;
            error.text=host.World.Construction.TrySetBoundaryAutomaticRepair(selected.Value,evt.newValue,out var reason)?string.Empty:reason;
            Refresh(selected);
        }
        private void RequestRepair()
        {
            if(!selected.HasValue || !host.World.Construction.TryReadBoundaryIntegrity(selected.Value,out var health))return;
            string reason;
            bool accepted=health.Broken?host.World.Construction.TryRequestBoundaryRebuild(selected.Value,out reason):
                host.World.Construction.TryRequestBoundaryRepair(selected.Value,out reason);
            error.text=accepted?string.Empty:reason;Refresh(selected);
        }
        private void SetResident(string id, bool allow)
        {
            if (!selected.HasValue) return;
            var current = host.World.Grid.GetBoundary(selected.Value).Admission;
            if (current.Mode != DoorAdmissionMode.SelectedResidents) { Refresh(selected); return; }
            var ids = new List<string>(current.ResidentIds);
            if (allow && !ids.Contains(id)) ids.Add(id); else if (!allow) ids.Remove(id);
            Apply(new DoorAdmission(DoorAdmissionMode.SelectedResidents, ids));
        }
        private void Apply(DoorAdmission admission)
        {
            if (host.World.TrySetDoorAdmission(selected.Value, admission, out var reason)) error.text = string.Empty;
            else error.text = reason;
            Refresh(selected);
        }
        private static bool Contains(IReadOnlyList<string> ids, string id)
        { for (int i=0;i<ids.Count;i++) if (ids[i]==id) return true; return false; }
        internal void Unbind()
        {mode.UnregisterValueChangedCallback(ModeChanged);automatic.UnregisterValueChangedCallback(AutomaticChanged);repair.clicked-=RequestRepair;maintenance.RemoveFromHierarchy();}
    }
}
