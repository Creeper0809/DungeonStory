using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;
using Subject = DungeonStory.World.Presentation.GridInspectionSubject;

namespace DungeonStory.World.Presentation
{
    // A box captures identities once. After release, never resolve the original rectangle again.
    internal sealed class GridMultiSelection : IDisposable
    {
        private readonly struct Target
        {
            internal readonly Subject Kind;
            internal readonly string Id;
            internal readonly CellCoord Cell;
            internal readonly long Token;
            internal Target(Subject kind, CellCoord cell, string id = null, long token = 0)
            { Kind = kind; Id = id; Cell = cell; Token = token; }

            internal (Subject, string, long, CellCoord) Key =>
                (Kind, Id, Token, Kind == Subject.Door || Kind == Subject.Ground && Token <= 0 ? Cell : default);
        }

        private sealed class ActionTile
        {
            internal readonly Button Button;
            internal readonly Label Count;
            internal readonly List<Target> Targets = new();
            private int displayed = -1;

            internal ActionTile(string key, string label, string icon, Action click)
            {
                Button = GridCommandTiles.Create("multi-" + key, label, icon, click);
                Count = new Label { pickingMode = PickingMode.Ignore };
                Count.AddToClassList("multi-count");
                Button.Add(Count);
                Refresh();
            }

            internal void Refresh()
            {
                if (displayed == Targets.Count) return;
                displayed = Targets.Count;
                Button.style.display = displayed == 0 ? DisplayStyle.None : DisplayStyle.Flex;
                Count.text = displayed.ToString();
            }
        }

        private sealed class SelectionList
        {
            internal readonly VisualElement View = new() { name = "multi-inspector" };
            private readonly Dictionary<string, int> counts = new(StringComparer.Ordinal);
            private readonly List<KeyValuePair<string, int>> sorted = new();
            private readonly List<(Label Name, Label Amount)> rows = new();

            internal void Begin() => counts.Clear();

            internal void Include(string name)
            {
                counts.TryGetValue(name, out int count);
                counts[name] = count + 1;
            }

            internal void Refresh()
            {
                // Action eligibility can change while the selected types stay the same.
                if (sorted.Count == counts.Count)
                {
                    int i = 0;
                    while (i < sorted.Count && counts.TryGetValue(sorted[i].Key, out int count) &&
                        count == sorted[i].Value) i++;
                    if (i == sorted.Count) return;
                }
                sorted.Clear();
                foreach (var pair in counts) sorted.Add(pair);
                sorted.Sort((a, b) => a.Value != b.Value
                    ? b.Value.CompareTo(a.Value) : string.CompareOrdinal(a.Key, b.Key));

                while (rows.Count < sorted.Count)
                {
                    var row = new VisualElement();
                    row.AddToClassList("multi-row");
                    var label = new Label();
                    var amount = new Label();
                    label.AddToClassList("multi-name");
                    amount.AddToClassList("multi-amount");
                    row.Add(label);
                    row.Add(amount);
                    View.Add(row);
                    rows.Add((label, amount));
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    var (label, amount) = rows[i];
                    bool visible = i < sorted.Count;
                    label.parent.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                    if (!visible) continue;
                    label.text = sorted[i].Key;
                    amount.text = sorted[i].Value.ToString();
                }
            }
        }

        private readonly GridWorldBehaviour host;
        private readonly GridWorkOrderGroups groups;
        private readonly GridFacilityView figures;
        private readonly Label status;
        private readonly VisualElement toolbar, tiles;
        private readonly ScrollView controls;
        private readonly SelectionList inspector = new();
        private readonly Dictionary<(Subject Kind, string Id, bool Terrain), string> typeNames = new();
        private readonly Dictionary<string, IConstructionBlueprint> sites = new();
        private readonly Dictionary<string, ActionTile> actions = new();
        private readonly List<Target> selection = new();
        private readonly HashSet<(Subject, string, long, CellCoord)> keys = new();
        private readonly Dictionary<(Subject Kind, string Id), CellCoord> positions = new();
        private readonly HashSet<CellCoord> marked = new();
        private readonly HashSet<string> markedBuildings = new();
        private readonly List<RectInt> footprints = new();
        private readonly List<CellCoord> corners = new();
        private GridWorld world;
        private float nextRefresh;
        private (CellCoord Start, CellCoord End, bool Add)? drag;
        internal bool Active => selection.Count != 0;

        internal GridMultiSelection(GridWorldBehaviour host, VisualElement toolbar, Label status, GridWorkOrderGroups groups)
        {
            this.host = host;
            this.status = status;
            this.groups = groups;
            figures = host.GetComponent<GridFacilityView>();
            this.toolbar = toolbar;
            controls = toolbar.Q<ScrollView>("facility-controls");
            controls.Add(inspector.View);
            tiles = new VisualElement { name = "multi-actions", pickingMode = PickingMode.Ignore };
            toolbar.Q("selection-command-bar").Add(tiles);
            foreach (string key in new[] { "gather", "log", "clear", "excavate", "hunt", "survey", "demolish", "cancel" })
            {
                var (label, icon) = GridWorkOrderGroups.Command(key);
                AddTile(key, label, icon);
            }
            AddTile("dress", "도축", "meat");
            AddTile("draft", "징집", "draft");
            AddTile("release", "징집 해제", "draft");
            Clear();
        }

        private void AddTile(string key, string label, string icon)
        {
            var tile = new ActionTile(key, label, icon, () => Issue(key));
            if (key == "dress") tile.Button.tooltip = "요리와 의학 숙련도에 따라 사체를 손질합니다.";
            actions.Add(key, tile);
            tiles.Add(tile.Button);
        }

        internal void Clear()
        {
            world = null;
            drag = null;
            if (toolbar.ClassListContains("multi-active")) controls.scrollOffset = Vector2.zero;
            selection.Clear();
            keys.Clear();
            typeNames.Clear();
            ClearMarks();
            toolbar.RemoveFromClassList("multi-active");
        }

        internal void Begin(bool additive)
        {
            if (!additive || world != host.World) Clear();
            world = host.World;
            drag = null;
            ReadPositions();
        }

        internal void IncludeInspector(GridInspectionSelection item, CellCoord? at, long wildlife, BoundaryCoord? door)
        {
            if (!item.Present) return;
            if (item.Kind == Subject.Ground)
            {
                if (wildlife > 0 && world.Construction.Ground.TryReadWildlife(wildlife, out var animal))
                    Add(new Target(Subject.Ground, animal.Cell, animal.DefinitionId, wildlife));
                else if (wildlife == 0 && at.HasValue) ReadGround(at.Value, Add, false);
            }
            else if (item.Kind == Subject.Door && door.HasValue)
                Add(new Target(item.Kind, new CellCoord(door.Value.X, door.Value.Y), token:(long)door.Value.Axis));
            else if (item.Kind == Subject.Facility && item.Id != null && world.Facilities.TryGetSnapshot(item.Id, out var node))
                Add(new Target(item.Kind, node.Cell, item.Id, node.PlacementRevision));
            else if (item.Id != null && positions.TryGetValue((item.Kind,item.Id), out var cell))
                Add(new Target(item.Kind, cell, item.Id));
        }

        private void Add(Target entry)
        {
            if (keys.Add(entry.Key)) selection.Add(entry);
        }

        internal void IncludeBox(CellCoord a, CellCoord b) => Collect(a,b,Add);

        private bool Visible(CellCoord c) => world.Grid.Contains(c) && LocalExplorationVisibility.CanInspect(world, c);
        private static CellCoord Cell(Vector2 p) => new(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y));

        private void ReadPositions()
        {
            positions.Clear();
            var construction = world.Construction;
            sites.Clear();
            foreach (var site in construction.SiteSnapshots)
            {
                if (site.IsCancelled) continue;
                positions[(Subject.Site, site.Id)] = site.Cell;
                sites[site.Id] = site.Definition;
            }
            foreach (var supply in construction.SupplySnapshots)
                if (supply.IsStockpile) positions[(Subject.Supply, supply.Id)] = supply.Cell;
            var workers = construction.Workforce.WorkerSnapshots;
            for (int i=0; i<workers.Count; i++)
                positions[(Subject.Worker, workers[i].Id)] = Cell(figures.GetDisplayedWorkerPosition(workers[i], i));
            foreach (var customer in world.Shops.Customers)
                positions[(Subject.Customer, customer.CharacterId)] = Cell(figures.GetDisplayedCustomerPosition(customer));
            var prisoners = world.Captivity.Prisoners;
            for (int i=0; i<prisoners.Count; i++)
                positions[(Subject.Prisoner, prisoners[i].CharacterId)] = Cell(figures.GetDisplayedPrisonerPosition(prisoners[i], i));
            for (int i=0; i<world.Defense.ActiveCount; i++)
            {
                var enemy = world.Defense.ReadInvader(i);
                positions[(Subject.Invader, enemy.CharacterId)] = new CellCoord(Mathf.FloorToInt(enemy.X+.5f),Mathf.FloorToInt(enemy.Y+.5f));
            }
        }

        private void Collect(CellCoord a, CellCoord b, Action<Target> add)
        {
            int left=Math.Min(a.X,b.X), right=Math.Max(a.X,b.X), bottom=Math.Min(a.Y,b.Y), top=Math.Max(a.Y,b.Y);
            foreach (var pair in positions)
            {
                var c = pair.Value;
                if (c.X>=left && c.X<=right && c.Y>=bottom && c.Y<=top && Visible(c))
                    add(new Target(pair.Key.Kind,c,pair.Key.Id));
            }
            for (int y=bottom; y<=top; y++)
            for (int x=left; x<=right; x++)
            {
                var c = new CellCoord(x,y);
                if (!Visible(c)) continue;
                ReadGround(c, add, true);
                var placements = world.Grid.GetPlacements(c);
                for (int i=0; i<placements.Count; i++)
                    if (world.Facilities.TryGetSnapshot(placements[i].Id, out var facility))
                        add(new Target(Subject.Facility,c,facility.Id,facility.PlacementRevision));
                if (IsDoor(c, BoundaryAxis.Vertical)) add(new Target(Subject.Door,c,token:(long)BoundaryAxis.Vertical));
                if (IsDoor(c, BoundaryAxis.Horizontal)) add(new Target(Subject.Door,c,token:(long)BoundaryAxis.Horizontal));
            }
        }

        private bool IsDoor(CellCoord cell, BoundaryAxis axis) =>
            world.Grid.GetBoundary(new BoundaryCoord(cell.X,cell.Y,axis)).Kind is BoundaryKind.OpenDoor or BoundaryKind.ClosedDoor;

        private void ReadGround(CellCoord cell, Action<Target> add, bool includeAnimals)
        {
            var ground = world.Construction.Ground;
            if (ground.TryReadNode(cell,out var node) && node.Wildlife.Id == 0)
                add(new Target(Subject.Ground,cell,node.DefinitionId));
            else if (ground.ReadPilesAt(cell).Count > 0) add(new Target(Subject.Ground,cell,token:-1));
            if (includeAnimals && ground.TryReadWildlifeAt(cell, out var animal))
                add(new Target(Subject.Ground,cell,animal.DefinitionId,animal.Wildlife.Id));
        }

        private void Mark(CellCoord cell)
        {
            if (marked.Add(cell)) corners.Add(cell);
        }

        private string TypeName(Subject kind, string id, bool terrain = false, string boundaryName = null)
        {
            var key = (kind, id, terrain);
            if (typeNames.TryGetValue(key, out string name)) return name;
            var content = host.Definition.Content;
            if (kind == Subject.Ground)
            {
                name = content.HarvestDisplayName(id);
                if (terrain) name += " 지층";
            }
            else
            {
                name = boundaryName ?? (content.TryReadFacilityLabel(id, out string label, out _) ? label : "시설");
                if (kind == Subject.Site) name += " (건설 중)";
            }
            return typeNames[key] = name;
        }

        private bool Inspect(Target t, out string name)
        {
            name = null;
            var cell = t.Cell;
            if (t.Kind == Subject.Ground)
            {
                var ground = world.Construction.Ground;
                if (t.Token > 0)
                {
                    if (!ground.TryReadWildlife(t.Token,out var animal) || !Visible(animal.Cell)) return false;
                    name = TypeName(t.Kind, animal.DefinitionId);
                    Mark(animal.Cell);
                    if (animal.OrderedUnits > 0) actions["cancel"].Targets.Add(t);
                    else if (ground.HuntOrderBlockReason(animal.Cell).Length == 0)
                        actions[animal.Wildlife.Mood == WildlifeMood.Dead ? "dress" : "hunt"].Targets.Add(t);
                    return true;
                }
                if (!Visible(cell)) return false;
                if (t.Token < 0)
                {
                    if (ground.ReadPilesAt(cell).Count == 0) return false;
                    name = "바닥 물품";
                }
                else
                {
                    if (!ground.TryReadNode(cell,out var node) || node.Wildlife.Id != 0 || node.DefinitionId != t.Id) return false;
                    bool dig = node.ExcavatesTerrain;
                    name = TypeName(t.Kind, node.DefinitionId, dig);
                    if (ground.CanCancelHarvest(cell,!dig,dig)) actions["cancel"].Targets.Add(t);
                    if ((!dig || !ground.HasExcavationPlan(cell)) && ground.OrderableHarvestUnits(cell) > 0)
                        actions[dig ? "excavate" : groups.Resolve(node.DefinitionId,node.OrderGroup,false).Tool].Targets.Add(t);
                }
            }
            else if (t.Kind == Subject.Facility)
            {
                if (!world.Facilities.TryGetSnapshot(t.Id,out var facility) || facility.PlacementRevision != t.Token ||
                    !MarkBuilding(t.Id)) return false;
                name = TypeName(t.Kind, facility.Definition.Id);
                if (!GridFacilityPanel.IsUpgradeableCore(facility) && (facility.Ruined || world.Facilities.CanRemove(t.Id,out _)))
                    actions["demolish"].Targets.Add(t);
                return true;
            }
            else if (t.Kind == Subject.Door)
            {
                if (!Visible(cell) || !IsDoor(cell,(BoundaryAxis)t.Token)) return false;
                name = "문";
            }
            else
            {
                if (!positions.TryGetValue((t.Kind,t.Id), out cell) || !Visible(cell)) return false;
                if (t.Kind == Subject.Site)
                {
                    var site = sites[t.Id];
                    name = TypeName(t.Kind, site.Id, boundaryName: (site as BoundaryConstructionDefinition)?.DisplayName);
                    actions["cancel"].Targets.Add(t);
                }
                else name = t.Kind switch
                {
                    Subject.Supply => "적재 구역",
                    Subject.Worker => "주민",
                    Subject.Customer => "손님",
                    Subject.Prisoner => "포로",
                    Subject.Invader => "침입자",
                    _ => throw new ArgumentOutOfRangeException(nameof(t))
                };
                if (t.Kind == Subject.Supply && world.Facilities.CanRemove(t.Id,out _)) actions["demolish"].Targets.Add(t);
                if (t.Kind == Subject.Worker && world.Residents.TryRead(t.Id,out _))
                {
                    if (world.CharacterOrderQuery.IsDrafted(t.Id)) actions["release"].Targets.Add(t);
                    else actions["draft"].Targets.Add(t);
                    if (world.CharacterOrderQuery.TryRead(t.Id,out var order) && order.CanCancel) actions["cancel"].Targets.Add(t);
                }
            }
            Mark(cell);
            return true;
        }

        internal void Commit()
        {
            foreach (var action in actions.Values) action.Targets.Clear();
            ClearMarks();
            inspector.Begin();
            int count = 0;
            for (int i=0; i<selection.Count; i++)
            {
                var t = selection[i];
                if (Inspect(t, out string name))
                {
                    selection[count++] = t;
                    inspector.Include(name);
                }
                else keys.Remove(t.Key);
            }
            selection.RemoveRange(count,selection.Count-count);
            if (!Active) { Clear(); return; }
            foreach (var action in actions.Values) action.Refresh();
            inspector.Refresh();
            toolbar.AddToClassList("multi-active");
            nextRefresh = Time.unscaledTime + .15f;
        }

        internal void Show(GridOrderAreaOverlay overlay)
        {
            if (world != null && host.World != world) Clear();
            if (host.Selection.TryGetSelectionBox(out var a,out var b,out bool shift))
            {
                if (!drag.HasValue || drag.Value != (a,b,shift) || Time.unscaledTime >= nextRefresh)
                {
                    drag = (a,b,shift);
                    world = host.World;
                    ReadPositions();
                    if (shift && Active) Commit();
                    else ClearMarks();
                    world = host.World;
                    Collect(a,b,MarkPreview);
                    nextRefresh = Time.unscaledTime + .15f;
                }
                overlay.Show(a,b,corners,string.Empty,false,footprints);
                return;
            }
            if (!Active) { drag=null; overlay.Hide(); return; }
            if (drag.HasValue || Time.unscaledTime >= nextRefresh)
            {
                drag=null;
                ReadPositions();
                Commit();
            }
            if (corners.Count == 0 && footprints.Count == 0) { overlay.Hide(); return; }
            var anchor = corners.Count > 0 ? corners[0] : new CellCoord(footprints[0].x, footprints[0].y);
            overlay.Show(anchor,anchor,corners,string.Empty,true,footprints);
        }

        private void ClearMarks()
        {
            corners.Clear(); marked.Clear();
            footprints.Clear(); markedBuildings.Clear();
        }

        private void MarkPreview(Target t)
        {
            if (t.Kind == Subject.Facility) MarkBuilding(t.Id);
            else Mark(t.Cell);
        }

        private bool MarkBuilding(string id)
        {
            if (markedBuildings.Contains(id)) return true;
            if (!world.Grid.TryGetPlacement(id, out var placement)) return false;
            int left=int.MaxValue, bottom=int.MaxValue, right=int.MinValue, top=int.MinValue;
            for (int i=0; i<placement.Footprint.Count; i++)
            {
                var c = placement.GetCell(i);
                if (!Visible(c)) continue;
                left=Math.Min(left,c.X); right=Math.Max(right,c.X);
                bottom=Math.Min(bottom,c.Y); top=Math.Max(top,c.Y);
            }
            if (left > right) return false;
            markedBuildings.Add(id);
            footprints.Add(new RectInt(left,bottom,right-left+1,top-bottom+1));
            return true;
        }

        private void Issue(string command)
        {
            if (!Active || host.World != world || host.GameplayBlocked || !host.HomePresentationVisible) return;
            var targets = actions[command].Targets;
            var offered = new List<Target>(targets);
            ReadPositions();
            Commit();
            if (!Active || targets.Count == 0) { status.text = "지금은 지시할 수 없습니다."; return; }
            var eligible = new HashSet<(Subject,string,long,CellCoord)>();
            foreach (var t in targets) eligible.Add(t.Key);
            if (command == "demolish") offered.Sort((a,b) => b.Cell.Y.CompareTo(a.Cell.Y));
            string failure = null;
            foreach (var t in offered)
            {
                if (!eligible.Contains(t.Key)) { failure ??= "일부 대상의 상태가 바뀌었습니다."; continue; }
                if (!Apply(command,t,out var reason)) failure ??= string.IsNullOrEmpty(reason) ? "일부 지시를 적용할 수 없습니다." : reason;
            }
            status.text = failure ?? string.Empty;
            ReadPositions();
            Commit();
        }

        private bool Apply(string command, Target t, out string reason)
        {
            reason = null;
            var ground = world.Construction.Ground;
            if (command == "draft" || command == "release")
                return world.CharacterOrderCommands.TrySetDrafted(t.Id,command=="draft",out reason);
            if (command == "demolish")
            {
                if (t.Kind == Subject.Facility && (!world.Facilities.TryGetSnapshot(t.Id,out var facility) ||
                    facility.PlacementRevision != t.Token || GridFacilityPanel.IsUpgradeableCore(facility))) return false;
                return GridFacilityPanel.TryDemolish(world,t.Id,t.Kind == Subject.Facility,out reason);
            }
            bool cancel = command == "cancel";
            if (t.Kind == Subject.Worker) return cancel && world.CharacterOrderCommands.TryCancel(t.Id,out reason);
            if (t.Kind == Subject.Site) return cancel && world.Construction.TryCancel(t.Id,out reason);
            if (t.Kind != Subject.Ground) return false;
            if (t.Token > 0) return cancel ? ground.TryCancelHunt(t.Token) : ground.TryOrderHunt(t.Token);
            if (!ground.TryReadNode(t.Cell,out var node) || node.DefinitionId != t.Id || node.Wildlife.Id != 0) return false;
            if (cancel) return ground.TryCancelHarvest(t.Cell,!node.ExcavatesTerrain,node.ExcavatesTerrain);
            int units = ground.OrderableHarvestUnits(t.Cell);
            if (units <= 0) return false;
            return node.ExcavatesTerrain && world.Exploration != null
                ? ground.TryRequestExcavationPlan(t.Cell)
                : ground.TryOrderHarvest(t.Cell,units);
        }

        public void Dispose()
        {
            Clear();
            tiles.RemoveFromHierarchy();
            inspector.View.RemoveFromHierarchy();
        }
    }
}
