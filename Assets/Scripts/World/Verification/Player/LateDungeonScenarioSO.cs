#if UNITY_EDITOR || DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Production;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // An authored, already established settlement. Only the initial state is staged;
    // its inhabitants, stocks, recipes and services use the ordinary game owners.
    [CreateAssetMenu(menuName = "DungeonStory/QA/Late dungeon scenario")]
    public sealed class LateDungeonScenarioSO : ScriptableObject
    {
        [Serializable] public sealed class Room { public string name; public RectInt bounds; public bool enclose = true; public bool underground; public bool floor=true; public bool connectServices; public bool lighting=true; }
        [Serializable] public sealed class Stair { public string name; public Vector2Int from, to; public int width = 3; public int landingLeft=2,landingRight=2; }
        [Serializable] public sealed class Door { public Vector2Int cell; public bool connectServices; }
        [Serializable] public sealed class Stock { public WorldItemSO item; public int initial, target; }
        [Serializable] public sealed class InitialNeedRange { public string need; public Vector2 range; }
        [Serializable] public sealed class Plan { public WorldItemSO product; public FacilityRecipeSO recipe; public int low, high; public ProductionStockScope scope=ProductionStockScope.Settlement; }
        [Serializable] public sealed class Site { public string name; public ResourceSiteDefinitionSO definition; public Vector2Int cell; }
        [Serializable] public sealed class Harvest { public WorldHarvestSourceSO source; public Vector2Int cell; public int units; public bool ordered; }
        [Serializable] public sealed class ConduitPoint { public Vector2Int cell; public int rotation; public FacilityBlueprintSO blueprint; }
        [Serializable] public sealed class Conduit { public string name; public PortMedium medium; public ConduitPoint[] points; public bool excavateChannel=true; }
        [Serializable] public sealed class Placement
        {
            public string name; public FacilityBlueprintSO blueprint; public Vector2Int cell; public bool employeeDorm;
            public Stock[] stock = Array.Empty<Stock>(); public Plan[] plans = Array.Empty<Plan>();
            public CropDefinitionSO crop; public string menu, serviceGroup; public int price, displayLow, displayHigh;
            [Range(0,1)] public float initialCropProgress;
            [Range(0,1)] public float initialCropMoisture=.6f;
            public WorldItemSO fluid; public int fluidUnits;
            public WorldItemSO dispatchItem; public string dispatchDestination; public int dispatchTarget; public float dispatchRate=2;
        }
        [Serializable] public sealed class Crew
        {
            public string name, work; public RectInt spawn; public int count;
            public CharacterSpeciesSO species; public WorldItemSO[] equipment;
            public string[] secondaryWork = Array.Empty<string>();
            public bool flexibleLeisure; public int[] scheduleOffsets = new[]{0};
        }
        [Serializable] public sealed class Setup
        {
            public WorldContentCatalogSO catalog;
            public WorldItemSO[] inventoryItems;
            public ResearchProjectSO[] researchQueue=Array.Empty<ResearchProjectSO>();
            public ResearchProjectSO[] initialKnowledge=Array.Empty<ResearchProjectSO>();
            public InitialNeedRange[] initialNeeds=Array.Empty<InitialNeedRange>();
            public int width, height, seed;
            public AnimationCurve surface;
            public Room[] rooms; public Stair[] stairs; public Placement[] facilities; public Crew[] crews;
            public Conduit[] conduits = Array.Empty<Conduit>();
            public Site[] sites=Array.Empty<Site>();
            public Harvest[] harvests=Array.Empty<Harvest>();
            public Door[] doors=Array.Empty<Door>();
            public Vector2Int[] excavations=Array.Empty<Vector2Int>();
            public RectInt[] lakes; public Vector2Int entry, core;
        }
        [SerializeField] private Setup layout;
#if UNITY_EDITOR
        public void ConfigureForAuthoring(Setup value) => layout = value ?? throw new ArgumentNullException(nameof(value));
#endif
        public CellCoord Entry => Cell(layout.entry);
        public CellCoord Core => Cell(layout.core);
        public int ResidentCount => layout.crews.Sum(c => c.count);
        public IEnumerable<string> Buffets => layout.facilities.Where(p => !string.IsNullOrEmpty(p.menu) && p.price>0).Select(p => p.name);
        public string MenuFor(string facility) => layout.facilities.Single(p => p.name == facility).menu;
        public IEnumerable<(string Name, RectInt Bounds)> Districts => layout.rooms.Select(r => (r.name, r.bounds));
        private static CellCoord Cell(Vector2Int p) => new(p.x, p.y);
        private static void Require(bool success, string why) { if (!success) throw new InvalidOperationException(why); }

        public GridWorld Create(out EnvironmentStepInputs inputs)
        {
            if (layout?.catalog == null || layout.width < 1 || layout.height < 1) throw new InvalidOperationException("Missing late dungeon layout.");
            int width = layout.width, height = layout.height;
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                cells[y * width + x] = new CellData(TerrainKind.Ground,
                    y < Mathf.RoundToInt(layout.surface.Evaluate(x)) ? CellArea.Blocked : CellArea.Exterior,
                    isNaturalTerrain: y < Mathf.RoundToInt(layout.surface.Evaluate(x)));
            void Carve(RectInt area, CellArea kind)
            {
                Require(area.xMin >= 0 && area.yMin >= 0 && area.xMax <= width && area.yMax <= height, "Room outside map: " + area);
                for (int y = area.yMin; y < area.yMax; y++) for (int x = area.xMin; x < area.xMax; x++)
                    // These are authored, already occupied rooms and service passages.
                    // Uncut terrain outside them remains natural and unexplored.
                    cells[y * width + x] = new CellData(TerrainKind.Ground, kind);
            }
            foreach (var room in layout.rooms) Carve(room.bounds, room.enclose || room.underground ? CellArea.Interior : CellArea.Exterior);
            foreach (var stair in layout.stairs)
                Carve(new RectInt(Math.Min(stair.from.x, stair.to.x) - 1, Math.Min(stair.from.y, stair.to.y),
                    Math.Abs(stair.from.x - stair.to.x) + stair.width, Math.Abs(stair.from.y - stair.to.y) + 4), CellArea.Interior);
            // Authored utility ducts are already excavated, just like the occupied rooms.
            foreach(var conduit in layout.conduits.Where(c=>c.excavateChannel))
                foreach(var point in conduit.points.Select(p=>p.cell))
                    if(cells[point.y*width+point.x].Area==CellArea.Blocked)
                        Carve(new RectInt(point.x,point.y,1,1),CellArea.Interior);
            var volumes = new List<LiquidCellVolume>();
            foreach (var lake in layout.lakes)
            {
                Carve(lake, CellArea.Exterior);
                for (int y = lake.yMin; y < lake.yMax; y++) for (int x = lake.xMin; x < lake.xMax; x++)
                    volumes.Add(new LiquidCellVolume(new CellCoord(x,y), "water", 20));
            }
            var world = layout.catalog.CreateWorld(width,height,new CellData(TerrainKind.Ground,CellArea.Exterior),null,
                Array.Empty<BuilderProfileSO>(),cells,new NaturalEnvironmentSetup(new LiquidDefinition("water",20,10,.1),
                    volumes,layout.sites.Select(s=>s.definition).Distinct().Select(s=>s.Compile()).ToArray(),
                    layout.sites.Select(s=>new ResourceSitePlacement(s.name,s.definition.Id,Cell(s.cell))).ToArray()));
            inputs = new EnvironmentStepInputs(20,70);
            foreach(var harvest in layout.harvests)
            {
                Require(world.Construction.Ground.TryAddNode(Cell(harvest.cell),harvest.source.Id,harvest.units),"Harvest source: "+harvest.cell);
                if(harvest.ordered)Require(world.Construction.Ground.TryOrderHarvest(Cell(harvest.cell),harvest.units),"Harvest order: "+harvest.cell);
            }
            foreach(var project in layout.initialKnowledge)
                Require(world.Research.TryGrantUnlock("established-dungeon:"+project.Id,project.Id,out var why),"Initial knowledge: "+why);
            var edges = new Dictionary<BoundaryCoord,CellBoundary>();
            void Edge(int x,int y,BoundaryAxis axis,BoundaryKind kind, bool services=false)
            {
                var at = new BoundaryCoord(x,y,axis);
                // A shared slab is the upper room's walkable floor as well as the
                // lower room's ceiling. Room authoring order must not erase it.
                if (kind == BoundaryKind.Roof && edges.TryGetValue(at,out var previous) && previous.Kind == BoundaryKind.Floor) return;
                edges[at] = new CellBoundary(kind, connectsServices:services);
            }
            foreach (var room in layout.rooms)
            {
                var b = room.bounds;
                for (int x = b.xMin; x < b.xMax; x++)
                {
                    if(room.floor) Edge(x,b.yMin,BoundaryAxis.Horizontal,BoundaryKind.Floor);
                    if(room.enclose) Edge(x,b.yMax,BoundaryAxis.Horizontal,BoundaryKind.Roof);
                }
                if(!room.enclose) continue;
                for(int y = b.yMin; y < b.yMax; y++)
                {
                    Edge(b.xMin,y,BoundaryAxis.Vertical,y == b.yMin ? BoundaryKind.ClosedDoor : BoundaryKind.Wall, y==b.yMin && room.connectServices);
                    Edge(b.xMax,y,BoundaryAxis.Vertical,y == b.yMin ? BoundaryKind.ClosedDoor : BoundaryKind.Wall, y==b.yMin && room.connectServices);
                }
            }
            foreach(var stair in layout.stairs)
                foreach(var point in new[]{stair.from,stair.to})
                    {
                        for(int dx=-1;dx<stair.width-1;dx++) Edge(point.x+dx,point.y,BoundaryAxis.Horizontal,BoundaryKind.Floor);
                        // Cut a doorway only where the shaft or an adjoining room
                        // has a wall. Open landings need no extra barrier.
                        foreach(int side in new[]{point.x-stair.landingLeft,point.x+stair.landingRight})
                        {
                            var edge=new BoundaryCoord(side,point.y,BoundaryAxis.Vertical);
                            if(!edges.TryGetValue(edge,out var boundary))continue;
                            bool services=boundary.ConnectsServices ||
                                layout.rooms.Any(r=>r.connectServices && r.bounds.Contains(new Vector2Int(side,point.y)));
                            Edge(side,point.y,BoundaryAxis.Vertical,BoundaryKind.ClosedDoor,services);
                        }
                    }
            foreach(var door in layout.doors) Edge(door.cell.x,door.cell.y,BoundaryAxis.Vertical,BoundaryKind.ClosedDoor,door.connectServices);
            Require(world.TryChangeBoundaries(edges.Select(e=>new BoundaryEdit(e.Key,e.Value)).ToArray(),out _,out var error),"Dungeon shell: "+error);
            foreach(var stair in layout.stairs)
                Require(world.TryAddTraversalLink(new TraversalLink(stair.name,Cell(stair.from),Cell(stair.to),TraversalKind.Stairs,
                    (Math.Abs(stair.to.y-stair.from.y)+Math.Abs(stair.to.x-stair.from.x))*100,openingWidth:stair.width),out error),"Stair "+stair.name+": "+error);
            foreach(var p in layout.facilities)
            {
                Require(p.blueprint != null,"Missing blueprint: "+p.name);
                Require(world.Facilities.TryPlaceForSetup(p.name,p.blueprint.Id,Cell(p.cell),0,out string why),"Place "+p.name+": "+why);
            }
            foreach(var route in layout.conduits)
            {
                var occupiedPorts=new HashSet<CellCoord>();
                foreach(var p in layout.facilities)
                {
                    world.Facilities.TryGetSnapshot(p.name,out var node);
                    var network=node.Definition.Network;
                    int mask=network.Ports(route.medium,true)|network.Ports(route.medium,false);
                    for(int side=0;side<4;side++) if((mask&(1<<side))!=0)
                        occupiedPorts.Add(network.PortCell(node.Cell,node.Rotation,route.medium,side));
                }
                foreach(var point in route.points)
                {
                    var cell=Cell(point.cell);
                    // A facility's own network port occupies this connection cell.
                    // The authored route continues through the facility network owner.
                    if(occupiedPorts.Contains(cell))continue;
                    Require(world.Facilities.TryPlaceForSetup(route.name+" "+point.cell,point.blueprint.Id,cell,point.rotation,out var why),"Conduit "+route.name+" "+point.cell+": "+why);
                }
            }
            foreach(var p in layout.facilities)
            {
                // The established city's authored stock policy replaces starter defaults.
                // Keep the actual stock owner and its validation for every change.
                foreach(var item in layout.inventoryItems)
                    if(world.Facilities.RequestedStock(p.name,item.Id)>0)
                        Require(world.Facilities.TryRequestStock(p.name,item.Id,0),"Clear default stock target "+p.name+"/"+item.Id);
                foreach(var stock in p.stock)
                {
                    if(stock.initial>0) Require(world.Facilities.TryDepositItem(p.name,stock.item.Id,stock.initial),"Initial finite stock "+p.name+"/"+stock.item.Id);
                    Require(world.Facilities.TryRequestStock(p.name,stock.item.Id,stock.target),"Stock target "+p.name+"/"+stock.item.Id);
                }
                if(p.fluidUnits>0) Require(world.Facilities.TryFillFluid(p.name,p.fluid.Id,p.fluidUnits),"Finite tank "+p.name);
                if(p.dispatchItem) Require(world.Facilities.ConfigureEjector(p.name,p.dispatchDestination,p.dispatchItem.Id,p.dispatchTarget,p.dispatchRate),"Dispatch "+p.name);
                world.Facilities.TryGetSnapshot(p.name,out var facility);
                // Plans are explicitly authored, including an empty list; hidden default
                // recipes must not consume ingredients behind the scenario author's back.
                foreach(var recipe in facility.Definition.ProductionOptions)
                    if(world.Facilities.TryReadProductionPlan(p.name,recipe.Key,out _)) world.Facilities.TryPauseProductionPlan(p.name,recipe.Key);
                foreach(var plan in p.plans)
                {
                    var matches=facility.Definition.ProductionOptions.Where(r=>r.Product==plan.product.Id && (!plan.recipe || r.Key==plan.recipe.OrderKey)).ToArray();
                    Require(matches.Length==1,"Ambiguous or missing production recipe: "+p.name+"/"+plan.product.Id);
                    Require(world.Facilities.TrySetProductionPlan(p.name,matches[0].Key,plan.low,plan.high,plan.scope),"Production plan: "+p.name);
                }
                if(p.crop)
                    foreach(var slot in world.Crops.Definitions.Single(d=>d.FacilityDefinition==p.blueprint.Id).Slots)
                        Require(world.Crops.TrySelectCrop(p.name,slot.Key,p.crop.Id,out var why,true),p.name+" crop: "+why);
                if(!string.IsNullOrEmpty(p.menu))
                {
                    Require(world.Shops.TrySetMenuOffer(p.name,p.menu,true,p.price),"Menu "+p.name);
                    Require(world.Shops.TrySetBuffetPlan(p.name,p.menu,p.displayLow,p.displayHigh),"Prepared food target "+p.name);
                }
            }
            int actorSeed=0;
            foreach(var crew in layout.crews) for(int i=0;i<crew.count;i++)
            {
                string actor=crew.name+" "+(i+1);
                var spawn=new CellCoord(crew.spawn.x+i%crew.spawn.width,crew.spawn.y);
                Require(world.Construction.Workforce.TryAdd(actor,spawn,12,origin:new CharacterOriginProfile(layout.seed+actorSeed++,
                    Array.Empty<InitialProficiency>(),actor,crew.species.Id)),"Resident "+actor);
                Require(world.Residents.TryEnroll(actor),"Enroll "+actor);
                var schedule=new ResidentScheduleSlot[24];
                for(int hour=0;hour<24;hour++)schedule[hour]=world.Residents.ScheduleAt(actor,hour);
                int offset=crew.scheduleOffsets[i%crew.scheduleOffsets.Length];
                for(int hour=0;hour<24;hour++)
                    Require(world.Residents.TrySetSchedule(actor,(hour+offset)%24,1,crew.flexibleLeisure && schedule[hour]==ResidentScheduleSlot.Leisure ? ResidentScheduleSlot.Anything : schedule[hour]),"Schedule "+actor);
                Require(world.TryGrantStartingEquipmentForSetup(actor,Array.ConvertAll(crew.equipment,e=>e.Id)),"Outfit "+actor);
                foreach(var work in world.Residents.WorkDefinitions)
                    Require(world.Residents.TrySetWorkPriority(actor,work.Id,
                        work.Id==crew.work || work.Id==ResidentWorkKinds.Firefighting ? 1 :
                        Array.IndexOf(crew.secondaryWork,work.Id)>=0 ? 2 : 0),"Work priority "+actor);
            }
            foreach(var project in layout.researchQueue)
                Require(world.Research.TryQueue(project.Id,out var why),"Queue research "+project.Label+": "+why);
            // Established bedrooms have real household assignments. Choose by the
            // actual route from the authored work/home district, not drawing distance.
            var sleepingPlaces=new List<string>();
            world.Residents.ReadSleepingPlaces(sleepingPlaces);
            var residentBeds=layout.facilities.Where(p=>p.employeeDorm)
                .Select(p=>p.name).ToHashSet(StringComparer.Ordinal);
            foreach(var worker in world.Construction.Workforce.WorkerSnapshots)
            {
                Require(world.Construction.Workforce.TryReadTraversalPolicy(worker.Id,out var policy),"Resident traversal "+worker.Id);
                var costs=world.Navigation.FindReachableCosts(worker.Cell,policy).Costs;
                var candidates=new List<(string id,long cost)>();
                foreach(string address in sleepingPlaces)
                {
                    if(!world.Facilities.TryGetServiceSnapshot(address,out var node) || !residentBeds.Contains(node.Id))continue;
                    var area=new WorkArea(node.Cell,node.Definition.ShapeAt(node.Rotation)).WithBodyHeightSideApproaches();
                    long nearest=long.MaxValue;
                    for(int i=0;i<area.GetStandCount(policy);i++)
                    {
                        var stand=area.Stand(i,policy);
                        if(costs.TryGetValue(stand,out long cost) && cost<nearest && area.CanInteract(world.Navigation,policy,stand))
                            nearest=cost;
                    }
                    if(nearest<long.MaxValue)candidates.Add((address,nearest));
                }
                bool assigned=false;
                foreach(var bed in candidates.OrderBy(p=>p.cost).ThenBy(p=>p.id,StringComparer.Ordinal))
                    if(world.Residents.TryAssignSleepingPlace(worker.Id,bed.id,out _)){assigned=true;break;}
                Require(assigned,"No free reachable bed for "+worker.Id+" at "+worker.Cell+
                    " (reachable rooms "+candidates.Count+" of "+residentBeds.Count+")");
            }
            foreach(var cell in layout.excavations)
                Require(world.Construction.Ground.TryRequestExcavationPlan(Cell(cell)),"Mining plan "+cell);
            // An established dungeon starts with already sown, staggered fields.
            // This checkpoint is authored once; all subsequent growth and inputs
            // use ordinary cultivation. No runtime replenishment or growth override.
            var planted=layout.facilities.Where(p=>p.crop && p.initialCropProgress>0).ToDictionary(p=>p.name);
            if(planted.Count>0 || layout.initialNeeds.Length>0)
            {
                var checkpoint=GridWorldPersistence.CaptureForSceneReload(world);
                // An established population has different times since its last meal,
                // drink and rest. This only authors the initial checkpoint; normal
                // need drain, service duration and physical consumption stay unchanged.
                var random=new System.Random(layout.seed);
                var people=checkpoint.residents.actors.ToArray();
                foreach(var setting in layout.initialNeeds)
                {
                    Require(setting.range.x>=0 && setting.range.y<=1 && setting.range.x<=setting.range.y,"Invalid initial need range: "+setting.need);
                    for(int i=people.Length-1;i>0;i--){int j=random.Next(i+1);(people[i],people[j])=(people[j],people[i]);}
                    // An established shift begins rested after its scheduled sleep.
                    // Rank the same distribution without adding rest to the population.
                    if(setting.need=="need:sleep")
                    {
                        int hour=(int)checkpoint.calendar.startHour;
                        people=people.OrderBy(person=>Enumerable.Range(1,person.schedule.Length)
                            .Where(back=>(ResidentScheduleSlot)person.schedule[(hour+person.schedule.Length-back)%person.schedule.Length]==ResidentScheduleSlot.Sleep)
                            .Sum(back=>person.schedule.Length-back)).ToArray();
                    }
                    for(int i=0;i<people.Length;i++)
                    {
                        var need=people[i].needs.SingleOrDefault(n=>n.id==setting.need);
                        Require(need!=null,"Unknown initial need: "+setting.need);
                        need.value=Mathf.Lerp(setting.range.x,setting.range.y,(i+.5f)/people.Length);
                    }
                }
                foreach(var plot in checkpoint.cultivation.plots)
                    if(planted.TryGetValue(plot.facility,out var p))
                    {
                        var crop=world.Crops.Definitions.Single(d=>d.FacilityDefinition==p.blueprint.Id).Slots
                            .Single(s=>s.Key==plot.slot).Crops.Single(c=>c.Id==p.crop.Id);
                        double age=crop.Stages.Sum(s=>s.Seconds)*p.initialCropProgress;
                        plot.crop=crop.Id;plot.moisture=p.initialCropMoisture;plot.work=0;
                        plot.stage=null;plot.growth=0;plot.job=DungeonStory.World.Cultivation.CultivationJob.Harvest;
                        foreach(var stage in crop.Stages)
                        {
                            if(age<stage.Seconds){plot.stage=stage.Key;plot.growth=age;plot.job=plot.moisture<=crop.WaterThreshold?DungeonStory.World.Cultivation.CultivationJob.Water:DungeonStory.World.Cultivation.CultivationJob.None;break;}
                            age-=stage.Seconds;
                        }
                    }
                Require(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out var established,out var why),"Established fields: "+why);
                world=established;
            }
            return world;
        }

        // A navigable facility can still be on the wrong side of a rotated
        // pipe. Record intake at the actual consumer, excluding initial stock.
        internal void ObserveServings(GridWorld world, System.IO.TextWriter output)
        {
            foreach (var p in layout.facilities)
            {
                if (string.IsNullOrEmpty(p.menu)) continue;
                Require(world.Shops.TryReadBuffetPlan(p.name,p.menu,out var plan),"Missing buffet plan: "+p.name);
                output.WriteLine(FormattableString.Invariant($"{world.Facilities.SimulatedSeconds:F3}\t{p.name}\t{plan.Ready}\t{plan.Remaining}"));
            }
        }

        public string CheckWaterDelivery(GridWorld world)
        {
            var log=new StringBuilder("facility\tinitial\tcurrent\tincreased\n");
            foreach(var p in layout.facilities)
            {
                Require(world.Facilities.TryGetSnapshot(p.name,out var node),"Missing consumer: "+p.name);
                var service=node.Definition.ServiceResources;
                int units=node.FluidUnits;
                if(service?.Fluid!=null)
                {
                    foreach(var tank in node.Reservoirs)
                        if(tank.Key==service.InputReservoir)
                            units=tank.Kind==service.Fluid?tank.Units:0;
                }
                else if(!p.fluid && !p.plans.Any(plan=>plan.recipe)) continue;
                log.AppendLine($"{p.name}\t{p.fluidUnits}\t{units}\t{units>p.fluidUnits}");
            }
            return log.ToString();
        }

        public string ValidateAccess(GridWorld world)
        {
            var log=new StringBuilder("Authored established dungeon; initial finite inventory only. No automatic restock from QA.\n");
            var actor=world.Construction.Workforce.WorkerSnapshots[0];
            Require(world.Construction.Workforce.TryReadTraversalPolicy(actor.Id,out var policy),"Missing real resident policy.");
            int failures=0;
            foreach(var p in layout.facilities)
            {
                world.Facilities.TryGetSnapshot(p.name,out var node);
                var area=new WorkArea(node.Cell,node.Definition.ShapeAt(node.Rotation)).WithBodyHeightSideApproaches();
                bool reachable=world.Navigation.TryFindNearestPosition(actor.Cell,policy,candidate=>area.CanInteract(world.Navigation,policy,candidate),out var stand);
                log.AppendLine($"{(reachable?"REACHABLE":"BLOCKED")}\t{p.name}\t{p.blueprint.DisplayName}\t{node.Cell}\t{stand}");
                if(!reachable)failures++;
            }
            foreach(var crew in world.Construction.Workforce.WorkerSnapshots)
                if(world.Navigation.FindPath(crew.Cell,Entry,policy).Status!=PathStatus.Success)
                { failures++;log.AppendLine("BLOCKED entry: "+crew.Id+" "+crew.Cell); }
            foreach(var group in layout.facilities.Where(p=>!string.IsNullOrEmpty(p.serviceGroup)).GroupBy(p=>p.serviceGroup))
            {
                var origin=group.First();
                foreach(var member in group.Skip(1))
                {
                    bool connected=world.Rooms.AreServiceConnected(Cell(origin.cell),Cell(member.cell));
                    log.AppendLine($"{(connected?"SERVICE CONNECTED":"SERVICE SPLIT")}\t{group.Key}\t{origin.name}\t{member.name}");
                    if(!connected)failures++;
                }
            }
            log.AppendLine("Failures="+failures);
            if(failures>0)
                for(int x=0;x<layout.width;x++)
                {
                    var c=new CellCoord(x,layout.entry.y);
                    if(!world.Navigation.CanOccupy(c,policy)) log.AppendLine("NO_STANDING "+c);
                    if(x>0 && world.Navigation.FindPath(c,new CellCoord(x-1,c.Y),policy).Status!=PathStatus.Success)
                        log.AppendLine("NO_ADJACENT_ROUTE "+c);
                }
            if(failures>0) throw new InvalidOperationException(log.ToString());
            return log.ToString();
        }
    }
}
#endif
