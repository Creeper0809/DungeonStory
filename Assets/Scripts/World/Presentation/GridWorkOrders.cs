using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // The inspector and the order palette use the same action for each resource.
    internal sealed class GridWorkOrderGroups
    {
        private readonly Dictionary<string,(string Tool,string Label,int Order)> catalog = new();

        internal GridWorkOrderGroups()
        {
            foreach (string row in Resources.Load<TextAsset>("WorkOrderGroups").text.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(row)) continue;
                var parts=row.Trim().Split(new[]{' '},3);
                catalog.Add(parts[1],(parts[0],parts[2],catalog.Count));
            }
        }

        internal (string Tool, string Key, string Target) Resolve(string id, string group, bool wildlife)
        {
            string key = catalog.ContainsKey(id) ? id : group;
            bool known = catalog.TryGetValue(key, out var row);
            string tool = wildlife ? "hunt" : known && row.Tool != "hunt" ? row.Tool : "gather";
            return (tool, key, row.Label);
        }

        internal int Rank(string key) => catalog.TryGetValue(key, out var row) ? row.Order : int.MaxValue;

        internal static (string Label, string Icon) Command(string tool) => tool switch
        {
            "gather" => ("채집", "order-gather"),
            "log" => ("벌목", "order-log"),
            "clear" => ("개간", "order-clear"),
            "excavate" => ("굴착", "order-excavate"),
            "hunt" => ("사냥", "order-hunt"),
            "survey" => ("조사", "order-survey"),
            "work-area" => ("작업 구역", "order-work-area"),
            "direct" => ("우선 작업", "order-direct"),
            "demolish" => ("철거", "order-demolish"),
            "cancel" => ("지시 취소", "order-cancel"),
            _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, "Unknown work order")
        };
    }

    // The palette owns the tools and their filters. Jobs and reservations stay in the world.
    internal sealed class GridWorkOrders : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement panel, tiles, launcher;
        private readonly GridOrderPopup popup;
        private readonly Label status;
        private readonly Action<string> choose;
        private readonly Action<CellCoord, string> facilityCommand;
        private readonly Action<CellCoord> directWork;
        private readonly Func<bool> canDirect;
        private readonly GridWorkOrderGroups orderGroups;
        private readonly Dictionary<string,List<(string Key,string Label,string Icon)>> choices = new();
        private readonly Dictionary<string,HashSet<string>> selections = new();
        private readonly Dictionary<string,(string Tool,string Key)> sourceFilters = new();
        private GridOrderSelection area;
        private GridWorld world;
        private string command;
        private HashSet<string> enabled;
        internal bool UsesArea => IsOpen && world == host.World && command != null && command != "direct" && command != "demolish";
        private int closedFrame=-1;
        internal bool BlocksPointer => popup.BlocksPointer || closedFrame==Time.frameCount;
        internal bool IsOpen => panel.style.display.value == DisplayStyle.Flex;

        internal GridWorkOrders(GridWorldBehaviour host, VisualElement root, Label status, Action<string> choose,
            Action<CellCoord,string> facilityCommand, Action<CellCoord> directWork, Func<bool> canDirect, GridWorkOrderGroups orderGroups)
        {
            this.host=host; this.status=status; this.choose=choose; this.facilityCommand=facilityCommand;
            this.directWork=directWork; this.canDirect=canDirect;
            launcher=root.Q("orders-open");
            panel=root.Q("orders-panel"); tiles=panel.Q("orders-tiles");
            popup=new GridOrderPopup(root);
            this.orderGroups=orderGroups;
            panel.RegisterCallback<GeometryChangedEvent>(PlaceStatus);
            panel.RegisterCallback<PointerDownEvent>(OnPanelDown,TrickleDown.TrickleDown);
            launcher.RegisterCallback<PointerDownEvent>(OnPanelDown,TrickleDown.TrickleDown);
            Hide();
        }

        internal void Open()
        {
            if (world != host.World) selections.Clear();
            world=host.World;
            tiles.Clear(); choices.Clear(); sourceFilters.Clear();
            Add("gather","풀과 열매, 돌과 파편 등을 모읍니다.");
            Add("log","다 자란 나무를 베거나 쓰러진 나무를 수거합니다.");
            Add("clear","묘목, 그루터기, 덤불을 제거합니다.");
            Add("excavate","지형을 파냅니다. 보이지 않는 칸은 굴착 계획으로 남깁니다.");
            Add("hunt","활·작살로 사냥할 동물이나 물고기, 도축할 사체를 지정합니다.",startsGroup:true);
            Add("survey","미탐험 지역과 지상에 남은 흔적을 조사합니다.");
            Add("work-area","탐험한 지역의 작업을 허용하거나 보류합니다.",startsGroup:true);
            Add("direct","선택한 주민에게 기존 작업을 지시합니다.");
            Add("demolish","철거할 시설을 클릭하세요.",startsGroup:true);
            Add("cancel","범위에 걸친 지시를 취소합니다. 조사는 요청 단위로 취소합니다.");
            BuildChoices();
            foreach (var pair in choices)
            {
                if (pair.Key=="direct" || pair.Key=="demolish") continue;
                var button=tiles.Q<Button>("orders-"+pair.Key);
                button.SetEnabled(pair.Value.Count!=0);
                if (!button.enabledSelf) button.tooltip="현재 이용할 수 있는 대상이 없습니다.";
                if (selections.TryGetValue(pair.Key,out var selected))
                    selected.RemoveWhere(key=>!pair.Value.Exists(option=>option.Key==key));
                RefreshBadge(pair.Key,button);
            }
            var direct=tiles.Q<Button>("orders-direct");
            direct.SetEnabled(canDirect());
            if (!direct.enabledSelf) direct.tooltip="먼저 작업을 지시할 주민을 선택하세요.";
            area=new GridOrderSelection(host,sourceFilters);
            launcher.AddToClassList("orders-active");
            panel.style.display=DisplayStyle.Flex;
        }

        private void BuildChoices()
        {
            void Option(string tool,string key,string label,string icon) => choices[tool].Add((key,label,icon));
            if (world.Exploration!=null)
            {
                Option("survey","unknown","미탐험 지역","survey");
                Option("work-area","allow","허용","work-allow");
                Option("work-area","hold","보류","work-hold");
            }
            var groups=new HashSet<string>(StringComparer.Ordinal);
            var wildlifeGroups=new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in world.Construction.Ground.HarvestDefinitions)
                if (source.Life?.Wildlife != null) wildlifeGroups.Add(source.OrderGroup);
            foreach (var source in world.Construction.Ground.HarvestDefinitions)
            {
                if (source.ExcavatesTerrain) continue;
                // A retired stationary source can still reference the same order group in old saves.
                // Only living targets can own a hunt filter, regardless of catalog order.
                if (source.Life?.Wildlife == null && wildlifeGroups.Contains(source.OrderGroup)) continue;
                bool mineral=DungeonResourceSiteView.IsMineral(world,source.Item);
                // Standalone outcrops only exist in legacy saves.
                if (mineral && source.OrderLabel==null && !HasOutcrop(source.Id)) continue;
                bool animal=source.Life?.Wildlife != null;
                var (tool,key,target)=orderGroups.Resolve(source.Id,source.OrderGroup,animal);
                sourceFilters.Add(source.Id,(tool,key));
                if (!groups.Add(key)) continue;
                string label=target ?? (animal ? null : source.OrderLabel) ?? host.Definition.Content.HarvestDisplayName(source.Id);
                Option(tool,key,label,HudIcons.Harvest(source.OrderGroup));
            }
            // Keep related resources together in the order defined by WorkOrderGroups.
            choices["gather"].Sort((a,b)=>orderGroups.Rank(a.Key).CompareTo(orderGroups.Rank(b.Key)));
            Option("excavate","terrain","일반 지형","excavate");
            Option("excavate","ore","광석","ore");
            if (world.Exploration!=null) Option("excavate","unseen","시야 밖 계획","survey");
            Option("cancel","harvest","자원 채취","harvest-cancel");
            Option("cancel","hunt","사냥·도축","hunt");
            Option("cancel","excavation","굴착","excavate");
            Option("cancel","site","건설·정비","site-cancel");
            if (world.Exploration!=null) Option("cancel","survey","조사 요청 전체","survey-cancel");
        }

        private void OnPanelDown(PointerDownEvent evt)
        {
            if (evt.button!=1 || !IsOpen) return;
            evt.StopPropagation();
            if (!BlocksPointer) choose("orders-close");
        }

        private void PlaceStatus(GeometryChangedEvent evt)
        {
            if (IsOpen) status.style.marginBottom=evt.newRect.height+12;
        }

        private void Add(string tool,string hint,bool startsGroup=false)
        {
            var (label,icon) = GridWorkOrderGroups.Command(tool);
            choices.Add(tool,new());
            var button=GridCommandTiles.Create("orders-"+tool,label,icon,() => Activate(tool),36);
            if (startsGroup) button.AddToClassList("order-group-start");
            var badge=HudIcons.Image("filter-idle",16);
            badge.pickingMode=PickingMode.Position;
            badge.AddToClassList("order-filter-badge");
            badge.style.display=DisplayStyle.None;
            badge.RegisterCallback<PointerOverEvent>(_ => HudIcons.SetImage(badge,"filter-hover"));
            badge.RegisterCallback<PointerOutEvent>(_ => HudIcons.SetImage(badge,BadgeIcon(tool)));
            button.Add(badge);
            button.RegisterCallback<PointerOverEvent>(_ =>
            {
                var description=button.enabledInHierarchy ? hint : button.tooltip;
                popup.Hover(button,label,description,SelectionLabel(tool),choices[tool].Count>0);
            });
            button.RegisterCallback<PointerOutEvent>(_ => popup.HideTip());
            button.RegisterCallback<PointerDownEvent>(evt =>
            {
                popup.HideTip();
                if (evt.button!=0 || evt.target!=badge || !button.enabledInHierarchy || choices[tool].Count==0) return;
                evt.StopPropagation();
                Activate(tool);
                OpenFilters(evt.position,label);
            },TrickleDown.TrickleDown);
            tiles.Add(button);
        }

        private bool Filtered(string tool)
        {
            if (!selections.TryGetValue(tool,out var selected)) return false;
            return tool=="work-area" ? selected.Contains("hold") : selected.Count!=choices[tool].Count;
        }

        private string SelectionLabel(string tool)
        {
            if (tool=="work-area") return Filtered(tool) ? "현재 설정   작업 보류" : "현재 설정   작업 허용";
            if (!Filtered(tool)) return null;
            var selected=selections[tool];
            if (selected.Count==0) return "선택한 대상 없음";
            var labels=new List<string>();
            foreach (var option in choices[tool])
                if (selected.Contains(option.Key)) labels.Add(option.Label);
            return "선택 대상   "+string.Join(" · ",labels);
        }

        private string BadgeIcon(string tool) => Filtered(tool) ? "filter" : "filter-idle";

        private void RefreshBadge(string tool,Button button)
        {
            var badge=button.Q<Image>(className:"order-filter-badge");
            badge.style.display=choices[tool].Count>0 ? DisplayStyle.Flex : DisplayStyle.None;
            HudIcons.SetImage(badge,BadgeIcon(tool));
            if (tool=="work-area") GridCommandTiles.SetLabel(button,Filtered(tool) ? "작업 보류" : "작업 구역");
        }

        private void Activate(string tool)
        {
            popup.Close();
            command=tool;
            foreach (var child in tiles.Children()) child.EnableInClassList("command-active",child.name=="orders-"+tool);
            choose("orders-target");
            status.text=string.Empty;
            area.Invalidate();
            var options=choices[tool];
            if (options.Count==0) return;
            if (!selections.TryGetValue(tool,out enabled))
            {
                selections.Add(tool,enabled=new());
                foreach (var option in options) enabled.Add(option.Key);
                if (tool=="work-area") enabled.Remove("hold");
            }
            if (enabled.Count==0) status.text=NoTargets;
        }

        private const string NoTargets="깔때기를 눌러 대상을 선택하세요.";

        private void OpenFilters(Vector2 pointer,string label)
        {
            popup.Open(pointer,label);
            if (command!="work-area") popup.AddOption("all","전체",null,() => ToggleTarget("all"));
            foreach (var option in choices[command])
                popup.AddOption(option.Key,option.Label,option.Icon,() => ToggleTarget(option.Key));
            popup.Refresh(enabled,choices[command].Count,command!="work-area");
        }

        private void ToggleTarget(string key)
        {
            var options=choices[command];
            if (key=="all")
            {
                bool clear=enabled.Count==options.Count;
                enabled.Clear();
                if (!clear) foreach (var option in options) enabled.Add(option.Key);
            }
            else if (command=="work-area") { enabled.Clear(); enabled.Add(key); }
            else if (!enabled.Add(key)) enabled.Remove(key);
            area.Invalidate();
            popup.Refresh(enabled,options.Count,command!="work-area");
            RefreshBadge(command,tiles.Q<Button>("orders-"+command));
            status.text=enabled.Count==0 ? NoTargets : string.Empty;
        }

        internal void ClosePopup() => popup.Close();

        internal void Apply(CellCoord cell)
        {
            if (!IsOpen || world!=host.World || command==null) { Hide(); return; }
            if (UsesArea) { ApplyArea(cell,cell); return; }
            if (!LocalExplorationVisibility.CanInspect(world,cell)) { status.text="현재 보이는 곳을 선택하세요."; return; }
            if (command=="direct") directWork(cell);
            else facilityCommand(cell,"facility-remove");
        }

        internal bool TargetsResources => command is "gather" or "log" or "excavate" or "hunt";

        internal void ShowPreview(GridOrderAreaOverlay overlay)
        {
            if (host.Selection.TryGetOrderArea(TargetsResources,out var start,out var end,out bool hovering))
                area.Preview(overlay,start,end,command,enabled,TargetsResources,hovering);
            else overlay.Hide();
        }

        internal void ApplyArea(CellCoord start, CellCoord end)
        {
            if (UsesArea) status.text=area.Apply(start,end,command,enabled);
        }

        private bool HasOutcrop(string source)
        {
            foreach (var node in world.Construction.Ground.NodeSnapshots)
                if (node.DefinitionId==source) return true;
            return false;
        }
        internal void Hide()
        {
            // The UI event and the world input can observe the same press in either order.
            if (IsOpen) closedFrame=Time.frameCount;
            launcher.RemoveFromClassList("orders-active");
            panel.style.display=DisplayStyle.None; command=null;
            popup.Close(); status.style.marginBottom=StyleKeyword.Null;
        }
        internal void Reset() { Hide(); world=null; area=null; selections.Clear(); }
        public void Dispose()
        {
            Reset();
            panel.UnregisterCallback<GeometryChangedEvent>(PlaceStatus);
            panel.UnregisterCallback<PointerDownEvent>(OnPanelDown,TrickleDown.TrickleDown);
            launcher.UnregisterCallback<PointerDownEvent>(OnPanelDown,TrickleDown.TrickleDown);
            popup.Dispose();
        }
    }
}
