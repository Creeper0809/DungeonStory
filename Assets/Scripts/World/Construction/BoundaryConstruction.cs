using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;
using ConstructionSite = DungeonStory.World.Construction.ConstructionSite<DungeonStory.World.Construction.IConstructionBlueprint>;

namespace DungeonStory.World.Construction
{
    public interface IBoundaryConstructionSpace
    {
        bool ContainsBoundary(BoundaryCoord edge);
        CellBoundary ReadBoundary(BoundaryCoord edge);
        CellCoord SiteCell(BoundaryCoord edge);
        bool CanChangeBoundaries(IReadOnlyList<BoundaryEdit> edits, out GridFailure failure);
        bool TryChangeBoundary(BoundaryCoord edge, CellBoundary boundary, out GridFailure failure);
    }

    // The site owns cargo and work. This component owns only the reserved edge and final spatial commit.
    internal sealed class BoundaryConstruction
    {
        internal sealed class Project
        {
            internal readonly BoundaryCoord Edge;
            internal readonly CellBoundary Before, After;
            internal Project(BoundaryCoord edge, CellBoundary before, CellBoundary after)
            { Edge = edge; Before = before; After = after; }
        }
        private readonly ConstructionSystem owner;
        private readonly IBoundaryConstructionSpace space;
        private readonly Dictionary<string, BoundaryConstructionDefinition> definitions = new(StringComparer.Ordinal);
        private readonly Dictionary<(BoundaryKind kind, bool services, BoundaryAxis axis), BoundaryConstructionDefinition> defaults = new();
        private readonly List<BoundaryConstructionDefinition> ordered = new();
        internal BoundaryIntegrity Integrity { get; }
        private BoundaryCoord? committing;
        internal IReadOnlyList<BoundaryConstructionDefinition> Definitions { get; }
        private readonly Dictionary<string, Project> projects = new(StringComparer.Ordinal);
        private readonly Dictionary<BoundaryCoord, string> edges = new();
        internal BoundaryConstruction(ConstructionSystem owner, IBoundaryConstructionSpace space)
        { this.owner = owner; this.space = space; Definitions = ordered.AsReadOnly();Integrity=new BoundaryIntegrity(owner,this,space); }
        internal void Register(BoundaryConstructionDefinition definition)
        {
            if (space == null || definition == null || !definitions.TryAdd(definition.Id, definition))
                throw new ArgumentException("Missing boundary construction integration or duplicate definition.");
            defaults.TryAdd((definition.Kind, definition.ConnectsServices,definition.Axis), definition);
            ordered.Add(definition);
        }
        internal void CopyDefinitionsTo(BoundaryConstruction target)
        { foreach (var definition in definitions.Values) target.Register(definition); }
        internal bool TryGetDefinition(string id, out BoundaryConstructionDefinition definition) => definitions.TryGetValue(id, out definition);
        internal BoundaryProfile ResolveProfile(string id)=>id!=null && definitions.TryGetValue(id,out var definition)
            ? definition.Profile : throw new ArgumentException("Unknown boundary profile: "+id);
        internal bool TryGet(string id, out Project project) => projects.TryGetValue(id, out project);
        internal BoundaryCoord? Edge(string id) => projects.TryGetValue(id, out var project) ? project.Edge : null;
        internal bool TryGetSite(BoundaryCoord edge, out string id) => edges.TryGetValue(edge, out id);
        internal static bool Same(CellBoundary a, CellBoundary b) => a.Equals(b);
        internal bool TryPlan(IReadOnlyList<BoundaryEdit> edits, out string reason, string definitionId = null)
        {
            reason = null;
            if (space == null || edits == null || edits.Count == 0) { reason = "건축 정의가 연결되지 않았습니다."; return false; }
            BoundaryConstructionDefinition selected = null;
            if (definitionId != null && !definitions.TryGetValue(definitionId, out selected))
            { reason = "등록되지 않은 경계 건설 정의입니다."; return false; }
            var unique = new HashSet<BoundaryCoord>();
            var proposed=new List<BoundaryEdit>(edits.Count);
            foreach (var edit in edits)
            {
                if (!unique.Add(edit.Edge) || !space.ContainsBoundary(edit.Edge) || edges.ContainsKey(edit.Edge) ||
                    !defaults.ContainsKey((edit.Value.Kind, edit.Value.ConnectsServices,edit.Edge.Axis)) ||
                    selected != null && (selected.Kind != edit.Value.Kind || selected.ConnectsServices != edit.Value.ConnectsServices || selected.Axis!=edit.Edge.Axis) ||
                    owner.OwnsSiteId(SiteId(edit.Edge)) || owner.HasSupply(SiteId(edit.Edge)) || owner.Travel.TryReadApproach(SiteId(edit.Edge), out _))
                { reason = "이미 예약된 위치이거나 건설할 수 없는 경계입니다."; return false; }
                var profile=(selected ?? defaults[(edit.Value.Kind,edit.Value.ConnectsServices,edit.Edge.Axis)]).Profile;
                if(edit.Value.Profile.Id!=null && !edit.Value.Profile.Equals(profile))
                {reason="경계 물성이 선택한 건설 정의와 다릅니다.";return false;}
                proposed.Add(new BoundaryEdit(edit.Edge,edit.Value.WithProfile(profile)));
            }
            if (!space.CanChangeBoundaries(proposed, out var failure)) { reason = failure.ToString(); return false; }
            foreach (var edit in edits)
            {
                var before = space.ReadBoundary(edit.Edge);
                var definition = selected ?? defaults[(edit.Value.Kind, edit.Value.ConnectsServices,edit.Edge.Axis)];
                var after=edit.Value.WithProfile(definition.Profile);
                if (Same(before, after)) continue;
                string id = SiteId(edit.Edge);
                var cell = space.SiteCell(edit.Edge);
                var site = new ConstructionSite(id, cell, definition, 0,
                    inventory => owner.BindStorage?.Invoke(inventory, id, cell, null), workArea: WorkArea.ForBoundary(edit.Edge));
                projects.Add(id, new Project(edit.Edge, before, after)); edges.Add(edit.Edge, id);
                owner.RegisterSite(site);
            }
            return true;
        }
        private static string SiteId(BoundaryCoord edge) => FormattableString.Invariant($"boundary/{(int)edge.Axis}/{edge.X}/{edge.Y}");
        internal bool IsCommitting(BoundaryCoord edge)=>committing.HasValue && committing.Value.Equals(edge);
        internal void SpatialChanged(IReadOnlyList<BoundaryDelta> changes)=>Integrity.SpatialChanged(changes);
        internal BuildSpecification MaintenanceSpecification(BoundaryConstructionDefinition definition,ConstructionProjectKind kind,double points)=>kind switch
        {
            ConstructionProjectKind.Repair when double.IsFinite(points) && points>0 && points<=definition.HitPoints=>definition.Construction.ForFraction(points/definition.HitPoints),
            ConstructionProjectKind.Rebuild when points==0=>definition.Construction,
            _=>throw new ArgumentException("Invalid boundary maintenance specification.")
        };
        internal bool TryPlanMaintenance(BoundaryCoord edge,ConstructionProjectKind kind,out string reason)
        {
            reason=null;
            if(!Integrity.TryReadRestoration(edge,out var definition,out var after,out double health) ||
                (kind==ConstructionProjectKind.Repair?health<=0 || health>=definition.HitPoints:kind!=ConstructionProjectKind.Rebuild || health!=0))
            {reason="손상된 경계는 수리하고 파괴된 경계는 재건할 수 있습니다.";return false;}
            string id=SiteId(edge);
            if(edges.ContainsKey(edge) || owner.OwnsSiteId(id) || owner.HasSupply(id) || owner.Travel.TryReadApproach(id,out _))
            {reason="기존 경계 작업과 남은 자재 회수를 먼저 마쳐야 합니다.";return false;}
            var before=space.ReadBoundary(edge);
            if(kind==ConstructionProjectKind.Rebuild && !space.CanChangeBoundaries(new[]{new BoundaryEdit(edge,after)},out var failure))
            {reason=failure.ToString();return false;}
            double points=kind==ConstructionProjectKind.Repair?definition.HitPoints-health:0;
            var cell=space.SiteCell(edge);
            var site=new ConstructionSite(id,cell,definition,0,inventory=>owner.BindStorage?.Invoke(inventory,id,cell,null),
                MaintenanceSpecification(definition,kind,points),kind,points,workArea:WorkArea.ForBoundary(edge));
            projects.Add(id,new Project(edge,before,after));edges.Add(edge,id);owner.RegisterSite(site);return true;
        }
        internal void CancelMaintenance(BoundaryCoord edge)
        {
            if(!edges.TryGetValue(edge,out var id) || !owner.TryGetSite(id,out var site) || site.Kind==ConstructionProjectKind.Build)return;
            if(!owner.TryCancel(id,out var reason))throw new InvalidOperationException("Cannot cancel invalid boundary maintenance: "+reason);
        }
        internal void Broken(BoundaryCoord edge)
        {
            if(edges.TryGetValue(edge,out var id) && owner.TryGetSite(id,out var site) && site.Kind==ConstructionProjectKind.Build && projects.TryGetValue(id,out var project))
                projects[id]=new Project(edge,space.ReadBoundary(edge),project.After);
            else CancelMaintenance(edge);
        }
        private bool Compatible(ConstructionSite site,Project project)
        {
            if(site.Kind!=ConstructionProjectKind.Repair)return Same(space.ReadBoundary(project.Edge),project.Before);
            return Integrity.TryRead(project.Edge,out var health) && !health.Broken && health.Health<health.MaximumHealth &&
                space.ReadBoundary(project.Edge).Profile.Equals(project.After.Profile);
        }
        internal bool CanProgress(ConstructionSite site) => !projects.TryGetValue(site.Id, out var project) || Compatible(site,project);
        internal bool TryFinish(ConstructionSite site)
        {
            if (!projects.TryGetValue(site.Id, out var project) || !CanProgress(site)) return false;
            if(site.Kind==ConstructionProjectKind.Repair)return Integrity.FinishRepair(project.Edge,site.RepairPoints);
            committing=project.Edge;
            try{return space.TryChangeBoundary(project.Edge, project.After, out _);}
            finally{committing=null;}
        }
        internal void Cancel(string id)
        { if (projects.TryGetValue(id, out var project)) edges.Remove(project.Edge); }
        internal void Forget(string id)
        { if (projects.Remove(id, out var project) && edges.TryGetValue(project.Edge, out var occupant) && occupant == id) edges.Remove(project.Edge); }
        internal void Restore(ConstructionSite site, Project project)
        {
            if (space == null || site.Definition is not BoundaryConstructionDefinition definition ||
                site.Rotation != 0 || site.Kind!=ConstructionProjectKind.Build && site.Kind!=ConstructionProjectKind.Repair && site.Kind!=ConstructionProjectKind.Rebuild ||
                (site.Kind==ConstructionProjectKind.Repair?site.RepairPoints<=0 || site.RepairPoints>definition.HitPoints:site.RepairPoints!=0) ||
                !space.ContainsBoundary(project.Edge) || space.SiteCell(project.Edge) != site.Cell || definition.ConnectsServices != project.After.ConnectsServices || definition.Axis != project.Edge.Axis ||
                !definition.Profile.Equals(project.After.Profile) ||
                !site.IsCancelled && (!Compatible(site,project) || edges.ContainsKey(project.Edge)))
                throw new ArgumentException("Invalid saved boundary project: " + site.Id);
            projects.Add(site.Id, project);
            if (!site.IsCancelled) edges.Add(project.Edge, site.Id);
        }
    }
}
