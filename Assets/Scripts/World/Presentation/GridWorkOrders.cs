using System;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Owns the active map tool, never the jobs or their reservations.
    internal sealed class GridWorkOrders : IDisposable
    {
        private readonly GridWorldBehaviour host;
        private readonly VisualElement panel, tiles;
        private readonly Label status;
        private readonly Action<string> choose;
        private readonly Action<CellCoord, string> facilityCommand;
        private readonly Action<CellCoord> directWork;
        private readonly Func<bool> canDirect;
        private GridWorld world;
        private long shownSurveyRevision=-1;
        private string command, harvestSource;
        internal bool UsesArea => IsOpen && world==host.World && (command=="harvest" || command=="excavate" || command=="harvest-cancel" || command=="survey" || command=="work-allow" || command=="work-hold");
        internal bool IsOpen => panel.style.display.value == DisplayStyle.Flex;

        internal GridWorkOrders(GridWorldBehaviour host, VisualElement toolbar, Label status, Action<string> choose,
            Action<CellCoord,string> facilityCommand, Action<CellCoord> directWork, Func<bool> canDirect)
        {
            this.host=host; this.status=status; this.choose=choose; this.facilityCommand=facilityCommand; this.directWork=directWork;
            this.canDirect=canDirect;
            panel=toolbar.Q("orders-panel"); tiles=toolbar.Q("orders-tiles");
            panel.RegisterCallback<GeometryChangedEvent>(PlaceStatus);
            Hide();
        }
        internal void Toggle()
        {
            if (IsOpen) { Hide(); return; }
            long surveyRevision=host.World.Exploration?.SurveyRevision ?? -1;
            if (world != host.World || shownSurveyRevision!=surveyRevision)
            {
                world=host.World; shownSurveyRevision=surveyRevision; tiles.Clear();
                foreach (var source in world.Construction.Ground.HarvestDefinitions)
                {
                    if (source.ExcavatesTerrain) continue;
                    string id=source.Id;
                    Add("orders-harvest-"+id, host.Definition.ItemDisplayName(source.Item)+" 채취", GridCommandTiles.Symbol.Harvest,
                        () => Activate("harvest", id), "자원을 클릭하면 남은 양의 채취를 주민에게 맡깁니다.");
                }
                Add("orders-excavate", "굴착", GridCommandTiles.Symbol.Harvest, () => Activate("excavate"), "드래그한 영역을 굴착합니다.");
                Add("orders-harvest-cancel", "채취 취소", GridCommandTiles.Symbol.Cancel, () => Activate("harvest-cancel"), "드래그한 영역의 채취 지시를 취소합니다.");
                if (world.Exploration != null)
                {
                    Add("orders-survey", "조사", GridCommandTiles.Symbol.Work, () => Activate("survey"), "");
                    Add("orders-work-allow", "작업 허용", GridCommandTiles.Symbol.Work, () => Activate("work-allow"), "");
                    Add("orders-work-hold", "작업 보류", GridCommandTiles.Symbol.Cancel, () => Activate("work-hold"), "");
                    var orders=new System.Collections.Generic.List<DungeonStory.World.Exploration.SurveyOrderSnapshot>();
                    world.Exploration.CopySurveyOrders(orders);
                    for(int i=0;i<orders.Count;i++)
                    {
                        string orderId=orders[i].Id;
                        Add("orders-survey-cancel-"+orderId,"조사 "+(i+1)+" 취소",GridCommandTiles.Symbol.Cancel,() =>
                        {
                            bool ok=world.Exploration.TryCancelSurvey(orderId,out var failure);
                            status.text=ok ? string.Empty : failure;
                            if(ok) { Hide(); Toggle(); }
                        },orders[i].Status);
                    }
                }
                Add("orders-direct", "우선 작업", GridCommandTiles.Symbol.Work, () => Activate("direct"),
                    "주민을 선택한 뒤 대상을 클릭해 운반·제작 등의 기존 작업을 지시합니다.");
                Add("orders-demolish", "철거", GridCommandTiles.Symbol.Demolish, () => Activate("facility-remove"), "철거할 시설을 클릭하세요.");
                Add("orders-cancel", "현장 취소", GridCommandTiles.Symbol.Cancel, () => Activate("facility-cancel"), "취소할 건설·정비 현장을 클릭하세요.");
            }
            command=harvestSource=null;
            var direct=tiles.Q<Button>("orders-direct");
            direct.SetEnabled(canDirect());
            direct.tooltip=canDirect() ? "대상을 클릭해 선택한 주민에게 운반·제작 등의 작업을 지시합니다." : "먼저 작업을 지시할 주민을 선택하세요.";
            foreach (var button in tiles.Children()) button.RemoveFromClassList("command-active");
            panel.style.display=DisplayStyle.Flex;
        }
        private void PlaceStatus(GeometryChangedEvent evt)
        {
            if (IsOpen) status.style.marginBottom=evt.newRect.height+12;
        }
        private void Add(string name, string label, GridCommandTiles.Symbol icon, Action action, string hint)
        {
            var button=GridCommandTiles.Create(name,label,icon,() =>
            {
                foreach (var child in tiles.Children()) child.RemoveFromClassList("command-active");
                tiles.Q(name).AddToClassList("command-active"); action();
            });
            button.tooltip=hint; tiles.Add(button);
        }
        private void Activate(string command, string source=null)
        {
            this.command=command; harvestSource=source;
            choose("orders-target");
            status.text=string.Empty;
        }
        internal void Apply(CellCoord cell)
        {
            if (!IsOpen || world!=host.World || command==null) { Hide(); return; }
            if (!LocalExplorationVisibility.CanInspect(host.World,cell) && !UsesArea) { status.text="현재 보이는 곳을 선택하세요."; return; }
            if (command=="direct") { directWork(cell); return; }
            if (UsesArea) { ApplyArea(cell,cell); return; }
            facilityCommand(cell,command);
        }
        internal void ApplyArea(CellCoord start, CellCoord end)
        {
            if (!UsesArea) return;
            if (command=="survey" || command=="work-allow" || command=="work-hold")
            {
                var area=new System.Collections.Generic.List<CellCoord>();
                for(int y=Math.Min(start.Y,end.Y); y<=Math.Max(start.Y,end.Y); y++)
                for(int x=Math.Min(start.X,end.X); x<=Math.Max(start.X,end.X); x++) area.Add(new CellCoord(x,y));
                string failure;
                bool ok=command=="survey" ? world.Exploration.TryRequestSurvey(area,out _,out failure) :
                    world.Exploration.TrySetWorkAccess(area,command=="work-allow",out failure);
                status.text=ok ? string.Empty : failure;
                return;
            }
            var ground=world.Construction.Ground;
            bool failed=false;
            for (int y=Math.Min(start.Y,end.Y); y<=Math.Max(start.Y,end.Y); y++)
            for (int x=Math.Min(start.X,end.X); x<=Math.Max(start.X,end.X); x++)
            {
                var cell=new CellCoord(x,y);
                if (command=="harvest-cancel")
                {
                    ground.TryCancelHarvest(cell);
                    continue;
                }
                if (command=="excavate" && world.Exploration != null)
                {
                    if (!ground.TryRequestExcavationPlan(cell)) failed=true;
                    continue;
                }
                if (world.Exploration != null && world.Exploration.Read(cell)!=DungeonStory.World.Exploration.CellKnowledge.Visible)
                { failed=true; continue; }
                if (!ground.TryReadNode(cell,out var node)) continue;
                if (command=="excavate" ? !node.ExcavatesTerrain : node.DefinitionId!=harvestSource) continue;
                int remaining=node.Units-node.OrderedUnits;
                if (remaining>0 && !ground.TryOrderHarvest(cell,remaining)) failed=true;
            }
            status.text=failed ? "일부 자원의 채취 지시를 변경할 수 없습니다." : string.Empty;
        }
        internal void Hide() { panel.style.display=DisplayStyle.None; command=harvestSource=null; status.style.marginBottom=StyleKeyword.Null; }
        internal void Reset() { Hide(); world=null; }
        public void Dispose() { Reset(); panel.UnregisterCallback<GeometryChangedEvent>(PlaceStatus); }
    }
}
