using System;
using System.Collections.Generic;
using System.Text;
using DungeonStory.World.Exploration;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    // A drag is a read-only query. Resolve again on release before issuing any command.
    internal sealed class GridOrderSelection
    {
        private readonly GridWorldBehaviour host;
        private readonly GridWorld world;
        private readonly Dictionary<string,(string Tool,string Key)> sourceFilters;
        private readonly List<CellCoord> targets=new();
        private readonly List<(CellCoord Cell,int Units)> harvest=new();
        private readonly List<long> hunts=new(), revokeHunts=new();
        private readonly List<CellCoord> region=new();
        private readonly List<CellCoord> revoke=new();
        private readonly List<(string OrderId,CellCoord Cell)> surveyCells=new();
        private readonly HashSet<CellCoord> surveyCoverage=new();
        private readonly HashSet<string> surveys=new();
        private readonly List<string> sites=new();
        private readonly HashSet<CellCoord> marked=new();
        private readonly Dictionary<string,long> yields=new();
        private readonly StringBuilder text=new();
        private long units;
        private int plans;
        private string summary, blocked;
        private (CellCoord Start,CellCoord End,long Ground,long Construction,long View,long Access,long Surveys,long Water) last;

        internal GridOrderSelection(GridWorldBehaviour host,Dictionary<string,(string Tool,string Key)> sourceFilters)
        {
            this.host=host; world=host.World; this.sourceFilters=sourceFilters;
        }
        internal void Invalidate() => summary=null;

        internal void Preview(GridOrderAreaOverlay overlay,CellCoord start,CellCoord end,string tool,HashSet<string> filters,
            bool resource,bool hovering)
        {
            var view=world.Exploration;
            var key=(start,end,world.Construction.Ground.Revision,world.Construction.Revision,
                view?.Revision??0,view?.AllowedRevision??0,view?.SurveyRevision??0,tool=="hunt" ? world.Liquids?.Revision??0 : 0);
            if (summary==null || last!=key)
            {
                Resolve(start,end,tool,filters);
                summary=resource && targets.Count==1 ? string.Empty : Describe(tool,filters,resource);
                last=key;
            }
            if (hovering && targets.Count==0) { overlay.Hide(); return; }
            overlay.Show(start,end,targets,summary,resource && start==end && targets.Count==1);
        }

        private void Resolve(CellCoord start,CellCoord end,string tool,HashSet<string> filters)
        {
            targets.Clear(); harvest.Clear(); hunts.Clear(); revokeHunts.Clear(); region.Clear(); revoke.Clear(); surveys.Clear();
            sites.Clear(); marked.Clear(); yields.Clear(); units=0; plans=0;
            blocked=null;
            if (filters.Count==0) return;
            int left=Math.Min(start.X,end.X), right=Math.Max(start.X,end.X);
            int bottom=Math.Min(start.Y,end.Y), top=Math.Max(start.Y,end.Y);
            bool Inside(CellCoord c) => c.X>=left && c.X<=right && c.Y>=bottom && c.Y<=top;
            var view=world.Exploration;
            var ground=world.Construction.Ground;
            bool cancel=tool=="cancel";
            bool cancelHarvest=cancel && filters.Contains("harvest");
            bool cancelHunt=cancel && filters.Contains("hunt");
            bool cancelExcavation=cancel && filters.Contains("excavation");
            bool survey=tool=="survey" && filters.Contains("unknown");
            if (survey || cancel && filters.Contains("survey"))
            {
                surveyCells.Clear(); surveyCoverage.Clear();
                view.CopySurveyTargets(surveyCells);
                foreach (var entry in surveyCells)
                {
                    if (!Inside(entry.Cell)) continue;
                    if (survey) surveyCoverage.Add(entry.Cell);
                    else { surveys.Add(entry.OrderId); marked.Add(entry.Cell); }
                }
            }
            if (cancel && filters.Contains("site"))
                foreach (var site in world.Construction.SiteSnapshots)
                {
                    if (site.IsCancelled || !Inside(site.Cell) || !LocalExplorationVisibility.CanInspect(world,site.Cell)) continue;
                    sites.Add(site.Id); marked.Add(site.Cell);
                }
            for (int y=bottom;y<=top;y++)
            for (int x=left;x<=right;x++)
            {
                var cell=new CellCoord(x,y);
                if (cancel)
                {
                    bool staticNode=ground.TryReadNode(cell,out var cancelledNode) && cancelledNode.Wildlife.Id==0;
                    if ((cancelHarvest && staticNode || cancelExcavation) && ground.CanCancelHarvest(cell,cancelHarvest && staticNode,cancelExcavation))
                    { revoke.Add(cell); marked.Add(cell); }
                    if (cancelHunt && ground.TryReadWildlifeAt(cell,out var cancelledWildlife) && cancelledWildlife.OrderedUnits>0 &&
                        LocalExplorationVisibility.CanInspect(world,cell))
                    { revokeHunts.Add(cancelledWildlife.Wildlife.Id); marked.Add(cell); }
                    if (marked.Contains(cell)) targets.Add(cell);
                    continue;
                }
                var knowledge=view?.Read(cell)??CellKnowledge.Visible;
                if (tool=="work-area")
                {
                    if (knowledge!=CellKnowledge.Unknown && view.IsWorkAllowed(cell)!=filters.Contains("allow"))
                    { region.Add(cell); targets.Add(cell); }
                    continue;
                }
                if (tool=="excavate" && ground.HasExcavationPlan(cell))
                { blocked="이미 굴착 계획이 있음"; continue; }
                if (knowledge!=CellKnowledge.Visible)
                {
                    if (survey && knowledge==CellKnowledge.Unknown && !surveyCoverage.Contains(cell))
                    { region.Add(cell); targets.Add(cell); }
                    if (tool=="excavate" && filters.Contains("unseen"))
                    { plans++; region.Add(cell); targets.Add(cell); }
                    continue;
                }
                DungeonStory.World.Construction.GroundNodeSnapshot node;
                if (tool=="hunt" ? !ground.TryReadWildlifeAt(cell,out node) : !ground.TryReadNode(cell,out node)) continue;
                if (tool=="excavate")
                {
                    if (!node.ExcavatesTerrain) continue;
                    if (!filters.Contains(DungeonResourceSiteView.IsMineral(world,node.Item) ? "ore" : "terrain"))
                    { blocked="필터에서 제외됨"; continue; }
                }
                else if (node.ExcavatesTerrain || !sourceFilters.TryGetValue(node.DefinitionId,out var source) || source.Tool!=tool) continue;
                else if (!filters.Contains(source.Key)) { blocked="필터에서 제외됨"; continue; }
                if (tool!="hunt" && node.Wildlife.Id>0) continue;
                int remaining;
                if (tool=="hunt")
                {
                    string reason=ground.HuntOrderBlockReason(cell);
                    if (reason.Length>0) { blocked=reason; continue; }
                    remaining=node.Units;
                }
                else
                {
                    remaining=ground.OrderableHarvestUnits(cell);
                    if (remaining<=0)
                    {
                        blocked=ground.HarvestWaitReason(cell);
                        if (blocked.Length==0 && node.OrderedUnits>0) blocked="이미 작업 지정됨";
                        continue;
                    }
                }
                if (tool=="excavate" && view!=null) region.Add(cell);
                else if (tool=="hunt") hunts.Add(node.Wildlife.Id);
                else harvest.Add((cell,remaining));
                targets.Add(cell);
                units+=remaining;
                yields.TryGetValue(node.Item,out var count);
                yields[node.Item]=count+remaining;
            }
            if (start!=end) blocked=null;
            if (cancelHunt)
                foreach (var known in ground.NodeSnapshots)
                {
                    if (known.Wildlife.Id<=0 || known.OrderedUnits<=0 || LocalExplorationVisibility.CanInspect(world,known.Cell) ||
                        !Inside(known.Wildlife.LastSeen) || revokeHunts.Contains(known.Wildlife.Id)) continue;
                    revokeHunts.Add(known.Wildlife.Id);
                    if (marked.Add(known.Wildlife.LastSeen)) targets.Add(known.Wildlife.LastSeen);
                }
        }

        private string Describe(string tool,HashSet<string> filters,bool resource=false)
        {
            if (filters.Count==0) return "대상을 하나 이상 선택하세요.";
            if (targets.Count==0) return string.IsNullOrEmpty(blocked) ? "지정할 대상 없음" : blocked;
            if (tool=="work-area") return $"작업 {(filters.Contains("allow") ? "허용" : "보류")}  ·  {region.Count}칸";
            text.Clear();
            if (tool=="cancel")
            {
                text.Append("지시 취소  ·  ").Append(revoke.Count+revokeHunts.Count+sites.Count+surveys.Count).Append("건");
                if (sites.Count>0) text.Append("   건설·정비 ").Append(sites.Count);
                if (surveys.Count>0) text.Append("\n조사 요청 ").Append(surveys.Count).Append("건은 범위 전체 취소");
                return text.ToString();
            }
            if (units>0)
            {
                if (!resource)
                    text.Append("대상 ").Append(targets.Count-(tool=="survey" ? region.Count : 0))
                        .Append("곳   ·   예상 ").Append(units).Append("개");
                int i=0;
                foreach (var pair in yields)
                {
                    if (text.Length>0) text.Append(i%3==0 ? "\n" : "   ·   ");
                    text.Append(host.Definition.ItemDisplayName(pair.Key)).Append(resource ? " ×" : " ").Append(pair.Value);
                    i++;
                }
            }
            if (plans>0 || tool=="survey" && region.Count>0)
            {
                if (text.Length>0) text.Append('\n');
                if (plans>0) text.Append("시야 밖 굴착 계획  ").Append(plans).Append("칸");
                else text.Append("미탐험 지역 조사  ").Append(region.Count).Append("칸");
            }
            return text.ToString();
        }

        internal string Apply(CellCoord start,CellCoord end,string tool,HashSet<string> filters)
        {
            Invalidate();
            Resolve(start,end,tool,filters);
            if (targets.Count==0) return Describe(tool,filters);
            var ground=world.Construction.Ground;
            string reason=null;
            bool ok=true;
            if (region.Count>0)
            {
                if (tool=="work-area") ok=world.Exploration.TrySetWorkAccess(region,filters.Contains("allow"),out reason);
                else if (tool=="survey") ok=world.Exploration.TryRequestSurvey(region,out _,out reason);
                else foreach (var cell in region) ok &= ground.TryRequestExcavationPlan(cell);
            }
            foreach (var order in harvest) ok &= ground.TryOrderHarvest(order.Cell,order.Units);
            foreach (var id in hunts) ok &= ground.TryOrderHunt(id);
            foreach (var cell in revoke) ok &= ground.TryCancelHarvest(cell,filters.Contains("harvest"),filters.Contains("excavation"));
            foreach (var id in revokeHunts) ok &= ground.TryCancelHunt(id);
            foreach (var id in sites)
                if (!world.Construction.TryCancel(id,out var failure)) { ok=false; reason=failure; }
            foreach (var id in surveys)
                if (!world.Exploration.TryCancelSurvey(id,out var failure)) { ok=false; reason=failure; }
            return ok ? string.Empty : reason ?? "일부 지시를 적용할 수 없습니다.";
        }
    }
}
