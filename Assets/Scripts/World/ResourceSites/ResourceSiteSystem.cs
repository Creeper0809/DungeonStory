using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;


namespace DungeonStory.World.ResourceSites
{
    public interface IResourceExtraction
    {
        bool TryFind(CellCoord cell,string definition,out string siteId);
        void Allocate(double seconds,IReadOnlyList<ResourceExtractionRequest> requests,Span<double> grants);
    }
    public interface IResourceSourceReceiver
    {
        bool AcceptsFluid(string fluidKind);
        int CapacityPerCell { get; }
        int UnitsAt(CellCoord cell);
        int DepositCapacity(CellCoord cell,string fluidKind);
        bool TryDeposit(CellCoord cell,string fluidKind,int units);
    }
    public sealed class ResourceSiteDefinition
    {
        public string Id { get; }
        public string ResourceKind { get; }
        public double UnitsPerSecond { get; }
        public bool EmitsLiquid { get; }
        public bool PumpOnlyLiquid { get; }
        public float MaximumDepth { get; }
        public double CycleSeconds { get; }
        public double ActiveSeconds { get; }
        public ResourceSiteDefinition(string id, string resourceKind, double unitsPerSecond, bool emitsLiquid = false, float maximumDepth = 1, double cycleSeconds = 0, double activeSeconds = 0, bool pumpOnlyLiquid = false)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(resourceKind) || !double.IsFinite(unitsPerSecond) || unitsPerSecond <= 0 || !float.IsFinite(maximumDepth) || maximumDepth <= 0 || maximumDepth > 1)
                throw new ArgumentException("Invalid resource site definition.");
            if(!double.IsFinite(cycleSeconds)||!double.IsFinite(activeSeconds)||cycleSeconds<0||activeSeconds<0||(cycleSeconds==0?activeSeconds!=0:activeSeconds<=0||activeSeconds>cycleSeconds))throw new ArgumentException("Invalid resource activation cycle.");
            if (emitsLiquid && pumpOnlyLiquid) throw new ArgumentException("A pumped source cannot emit ambient liquid.");
            PumpOnlyLiquid=pumpOnlyLiquid;CycleSeconds=cycleSeconds;ActiveSeconds=activeSeconds;
            Id=id; ResourceKind=resourceKind; UnitsPerSecond=unitsPerSecond; EmitsLiquid=emitsLiquid; MaximumDepth=maximumDepth;
        }
    }
    [Serializable]
    public sealed class SavedResourceSiteDefinition
    {
        public string id,resourceKind;
        public double unitsPerSecond,cycleSeconds,activeSeconds;
        public bool emitsLiquid, pumpOnlyLiquid;
        public float maximumDepth;
    }
    [Serializable]
    public sealed class ResourceSitesCheckpoint
    {
        public SavedResourceSiteDefinition[] definitions;
        public SavedResourceSite[] sites;
    }
    [Serializable]
    public sealed class SavedResourceSite
    {
        public string id, definition;
        public int x, y;
        public double fractionalUnits, cyclePhase;
    }
    public readonly struct ResourceSiteView
    {
        public string Id { get; }
        public string DefinitionId { get; }
        public string ResourceKind { get; }
        public CellCoord Cell { get; }
        public bool EmitsLiquid { get; }
        public bool PumpOnlyLiquid { get; }
        internal ResourceSiteView(string id,ResourceSiteDefinition definition,CellCoord cell)
        {Id=id;DefinitionId=definition.Id;ResourceKind=definition.ResourceKind;Cell=cell;EmitsLiquid=definition.EmitsLiquid;PumpOnlyLiquid=definition.PumpOnlyLiquid;}
    }
    public readonly struct ResourceSitePlacement
    {
        public string Id { get; }
        public string DefinitionId { get; }
        public CellCoord Cell { get; }
        public ResourceSitePlacement(string id,string definitionId,CellCoord cell)
        {
            if(string.IsNullOrWhiteSpace(id)||string.IsNullOrWhiteSpace(definitionId))throw new ArgumentException("Invalid resource site placement.");
            Id=id;DefinitionId=definitionId;Cell=cell;
        }
    }
    public readonly struct ResourceExtractionRequest
    {
        public string SiteId { get; }
        public string ConsumerId { get; }
        public double RequestedUnits { get; }
        public ResourceExtractionRequest(string siteId, string consumerId, double requestedUnits)
        { SiteId=siteId; ConsumerId=consumerId; RequestedUnits=requestedUnits; }
    }
    public sealed class ResourceSiteSystem : IResourceExtraction
    {
        private sealed class Site
        {
            internal string Id;
            internal ResourceSiteDefinition Definition;
            internal CellCoord Cell;
            internal double Fraction, Phase;
        }
        private readonly Dictionary<string,ResourceSiteDefinition> definitions=new(StringComparer.Ordinal);
        private Dictionary<string,Site> sites=new(StringComparer.Ordinal);
        private readonly Dictionary<string,double> totals=new(StringComparer.Ordinal), budgets=new(StringComparer.Ordinal);
        private readonly HashSet<string> consumers=new(StringComparer.Ordinal);
        private IReadOnlyList<ResourceSiteDefinition> publishedDefinitions;
        private IReadOnlyList<ResourceSiteView> publishedSites;
        public IReadOnlyList<ResourceSiteView> Sites
        {
            get
            {
                if(publishedSites!=null)return publishedSites;
                var rows=new List<ResourceSiteView>(sites.Count);
                foreach(var site in sites.Values)rows.Add(new ResourceSiteView(site.Id,site.Definition,site.Cell));
                rows.Sort((a,b)=>StringComparer.Ordinal.Compare(a.Id,b.Id));
                return publishedSites=rows.AsReadOnly();
            }
        }
        public IReadOnlyList<ResourceSiteDefinition> Definitions=>publishedDefinitions??=new List<ResourceSiteDefinition>(definitions.Values).AsReadOnly();
        public bool RegisterDefinition(ResourceSiteDefinition definition)
        {
            if(definition==null||!definitions.TryAdd(definition.Id,definition))return false;
            publishedDefinitions=null;return true;
        }
        public bool TryAdd(string id,string definition,CellCoord cell)
        {
            if(string.IsNullOrWhiteSpace(id) || definition==null || !definitions.TryGetValue(definition,out var d) || sites.ContainsKey(id))return false;
            foreach(var existing in sites.Values)
                if(existing.Cell.Equals(cell) && existing.Definition.Id==definition)return false;
            sites.Add(id,new Site{Id=id,Definition=d,Cell=cell});publishedSites=null;return true;
        }
        public bool TryFind(CellCoord cell,string definition,out string siteId)
        {
            siteId=null;
            foreach(var site in sites.Values)if(site.Cell.Equals(cell) && site.Definition.Id==definition)
            {
                if(siteId!=null)throw new InvalidOperationException("Ambiguous resource site connection.");
                siteId=site.Id;
            }
            return siteId!=null;
        }
        // One call per logical step includes every active consumer. Unused capacity expires.
        public void Allocate(double seconds,IReadOnlyList<ResourceExtractionRequest> requests,Span<double> grants)
        {
            if(!double.IsFinite(seconds) || seconds<=0 || requests==null || grants.Length<requests.Count)throw new ArgumentException("Invalid extraction step.");
            totals.Clear();consumers.Clear();budgets.Clear();
            for(int i=0;i<requests.Count;i++)
            {
                var r=requests[i];
                if(r.SiteId==null || !sites.TryGetValue(r.SiteId,out var site) || site.Definition.EmitsLiquid || string.IsNullOrWhiteSpace(r.ConsumerId) || !consumers.Add(r.ConsumerId) || !double.IsFinite(r.RequestedUnits) || r.RequestedUnits<0)
                    throw new ArgumentException("Invalid or duplicate extraction request.");
                totals.TryGetValue(r.SiteId,out double total);
                if(!double.IsFinite(total+r.RequestedUnits))throw new ArgumentException("Resource request total exceeds finite capacity.");
                totals[r.SiteId]=total+r.RequestedUnits;
            }
            foreach(var site in sites.Values)
            {
                if(site.Definition.EmitsLiquid)continue;
                budgets[site.Id]=ActiveDuration(site,seconds)*site.Definition.UnitsPerSecond;
            }
            for(int i=0;i<requests.Count;i++)
            {
                var r=requests[i];double total=totals[r.SiteId];
                grants[i]=total==0?0:r.RequestedUnits*Math.Min(1,budgets[r.SiteId]/total);
            }
        }
        public long EmitSources(double seconds,IResourceSourceReceiver receiver)
        {
            if(!double.IsFinite(seconds) || seconds<=0 || receiver==null)throw new ArgumentException("Invalid liquid source step.");
            foreach(var definition in definitions.Values)
                if(definition.EmitsLiquid && !receiver.AcceptsFluid(definition.ResourceKind))
                    throw new InvalidOperationException("Unregistered liquid source material: " + definition.ResourceKind + " on " + definition.Id);
            long emitted=0;
            foreach(var site in sites.Values)
            {
                var d=site.Definition;
                if(!d.EmitsLiquid)continue;
                double active=ActiveDuration(site,seconds);
                int limit=Math.Max(0,(int)Math.Floor(receiver.CapacityPerCell*d.MaximumDepth)-receiver.UnitsAt(site.Cell));
                int capacity=Math.Min(limit,receiver.DepositCapacity(site.Cell,d.ResourceKind));
                if(capacity<=0){site.Fraction=0;continue;}
                double produced=d.UnitsPerSecond*active+site.Fraction;
                int units=(int)Math.Min(capacity,Math.Floor(produced));
                site.Fraction=produced>=capacity?0:produced-Math.Floor(produced);
                if(units>0)
                {
                    if(receiver.TryDeposit(site.Cell,d.ResourceKind,units))emitted+=units;
                    else site.Fraction=0;
                }
            }
            return emitted;
        }
        public ResourceSitesCheckpoint CaptureCheckpoint()
        {
            var rows=new SavedResourceSiteDefinition[definitions.Count];int index=0;
            foreach(var d in definitions.Values)rows[index++]=new SavedResourceSiteDefinition{id=d.Id,resourceKind=d.ResourceKind,unitsPerSecond=d.UnitsPerSecond,emitsLiquid=d.EmitsLiquid,pumpOnlyLiquid=d.PumpOnlyLiquid,maximumDepth=d.MaximumDepth,cycleSeconds=d.CycleSeconds,activeSeconds=d.ActiveSeconds};
            Array.Sort(rows,(a,b)=>StringComparer.Ordinal.Compare(a.id,b.id));
            return new ResourceSitesCheckpoint{definitions=rows,sites=Capture()};
        }
        public static ResourceSiteSystem FromCheckpoint(ResourceSitesCheckpoint checkpoint,Predicate<CellCoord> validCell)
        {
            if(checkpoint?.definitions==null||checkpoint.sites==null)throw new ArgumentException("Missing resource site checkpoint.");
            var candidate=new ResourceSiteSystem();
            foreach(var d in checkpoint.definitions)
                if(d==null || !candidate.RegisterDefinition(new ResourceSiteDefinition(d.id,d.resourceKind,d.unitsPerSecond,d.emitsLiquid,d.maximumDepth,d.cycleSeconds,d.activeSeconds,d.pumpOnlyLiquid)))throw new ArgumentException("Invalid or duplicate saved resource definition.");
            candidate.Restore(checkpoint.sites,validCell);return candidate;
        }
        public SavedResourceSite[] Capture()
        {
            var result=new SavedResourceSite[sites.Count];int i=0;
            foreach(var s in sites.Values)result[i++]=new SavedResourceSite{id=s.Id,definition=s.Definition.Id,x=s.Cell.X,y=s.Cell.Y,fractionalUnits=s.Fraction,cyclePhase=s.Phase};
            Array.Sort(result,(a,b)=>StringComparer.Ordinal.Compare(a.id,b.id));return result;
        }
        public void Restore(IReadOnlyList<SavedResourceSite> saved,Predicate<CellCoord> validCell)
        {
            if(saved==null || validCell==null)throw new ArgumentNullException();
            var candidate=new Dictionary<string,Site>(StringComparer.Ordinal);
            foreach(var s in saved)
            {
                if(s==null || string.IsNullOrWhiteSpace(s.id) || s.definition==null || !definitions.TryGetValue(s.definition,out var d) || !double.IsFinite(s.cyclePhase) || s.cyclePhase<0 || (d.CycleSeconds==0?s.cyclePhase!=0:s.cyclePhase>=d.CycleSeconds) || !double.IsFinite(s.fractionalUnits) || s.fractionalUnits<0 || s.fractionalUnits>=1 || !d.EmitsLiquid && s.fractionalUnits!=0 || !validCell(new CellCoord(s.x,s.y)) || candidate.ContainsKey(s.id))throw new ArgumentException("Invalid saved resource site.");
                foreach(var existing in candidate.Values)
                    if(existing.Cell.Equals(new CellCoord(s.x,s.y)) && existing.Definition.Id==s.definition)throw new ArgumentException("Duplicate resource site connection.");
                candidate.Add(s.id,new Site{Id=s.id,Definition=d,Cell=new CellCoord(s.x,s.y),Fraction=s.fractionalUnits,Phase=s.cyclePhase});
            }
            sites=candidate;publishedSites=null;
        }
        private static double ActiveDuration(Site site,double seconds)
        {
            var d=site.Definition;
            if(d.CycleSeconds==0)return seconds;
            double end=site.Phase+seconds;
            double ActiveUntil(double time)=>Math.Floor(time/d.CycleSeconds)*d.ActiveSeconds+Math.Min(time%d.CycleSeconds,d.ActiveSeconds);
            double active=ActiveUntil(end)-ActiveUntil(site.Phase);
            site.Phase=end%d.CycleSeconds;
            return Math.Max(0,Math.Min(seconds,active));
        }
    }
}
