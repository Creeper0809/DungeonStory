using System;
using System.Collections.Generic;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Equipment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private DirectedOrders directedOrders;
        public ICharacterOrderCommands CharacterOrderCommands => directedOrders.Commands;
        public ICharacterOrderQuery CharacterOrderQuery => directedOrders.Query;
        private readonly List<CharacterOrderOffer> directiveOffers = new();
        private readonly List<ItemInstanceView> directiveItems = new();

        private void ConfigureDirectedOrders()
        {
            tacticalSpace=new HomeTacticalSpace(this,actors,workforce.ResidentWork,equipment.WeaponUse,(actor,detail,failed)=>
            {
                if(failed)directedOrders.RejectExecution(actor,"tactics",detail);
                else directedOrders.Complete(actor,"tactics");
                if(!Residents.TryRead(actor,out _))RecordEquipmentOutcome(actor,"전술 행동 · "+detail);
            });
            residentSimulation.ConfigureTacticalWork(tacticalSpace);
            directedOrders=new DirectedOrders(new ResidentOrderControl(residentSimulation,Shops),
                new StationOrderSource(this,residentSimulation,stationWork,
                    "production",ResidentWorkKinds.Production,"우선 제작 (현재 주문 1회)",d=>d.RequiresProductionResident),
                new StationOrderSource(this,residentSimulation,stationWork,
                    "cooking",ResidentWorkKinds.Cooking,"우선 조리 (1회)",d=>d.IsRestaurantKitchen),
                new GroundOrderSource(workforce),new EquipOrderSource(this,residentSimulation,equipment),new TacticalOrderSource(tacticalSpace),
                new SiegeRecoveryOrderSource(this));
            residentSimulation.ConfigureDirectedWork(directedOrders.Execution);
            FacilitySimulation.ProductionCompleted+=(actor,station,item,units)=>
            {
                // Automatic production and prepared meals may not identify a worker.
                // Only a worker-attributed completion can finish that worker's order.
                if(actor!=null)directedOrders.Complete(actor,"production",station);
            };
            workforce.GroundHaulCompleted+=actor=>directedOrders.Complete(actor,"ground");
        }
        private void CompletedDirectedCooking(string actor)
        {
            if(directedOrders!=null && stationWork.TryGetAssignedStation(actor,out var station))
                directedOrders.Complete(actor,"cooking",station);
        }
        private void CompletedDirectedEquipment(string actor)
        {
            if(directedOrders==null)return;
            foreach(var worn in EquipmentQuery.ReadLoadout(actor))directedOrders.Complete(actor,"equip",worn.Instance);
        }
        public void CollectCharacterOrdersAt(string actor,CellCoord cell,List<CharacterOrderOffer> output)
        {
            if(output==null)throw new ArgumentNullException(nameof(output));
            output.Clear();if(!Grid.Contains(cell))return;
            Append(new OrderObject("cell",cell.X.ToString(System.Globalization.CultureInfo.InvariantCulture)+":"+cell.Y.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            for(int i=0;i<Defense.ActiveCount;i++)
            {
                var enemy=Defense.ReadInvader(i);
                if(!enemy.IsDowned && (int)Math.Floor(enemy.X+.5f)==cell.X && (int)Math.Floor(enemy.Y+.5f)==cell.Y)Append(new OrderObject("character",enemy.CharacterId));
            }
            CollectSiegeStructuresAt(cell,siegeTargets);
            foreach(var structure in siegeTargets)Append(new OrderObject("siege-structure",structure.Id));
            foreach(var placement in Grid.GetPlacements(cell))
                if(Facilities.TryGetSnapshot(placement.Id,out _))Append(new OrderObject("facility",placement.Id));
            foreach(var pile in Construction.Ground.ReadPilesAt(cell))
                Append(new OrderObject("ground",WorkforceSimulation.GroundPileKey(cell,pile.Item)));
            IndividualItems.Collect(null,directiveItems);
            foreach(var item in directiveItems)
                if(ItemInstances.TryReadLooseLocation(item.Container,out var site,out int x,out int y) && site==WorldSites.Local && x==cell.X && y==cell.Y)
                    Append(new OrderObject("individual",item.Id));
            void Append(OrderObject target)
            {
                directedOrders.CollectOffers(actor,target,directiveOffers);
                output.AddRange(directiveOffers);
            }
        }
    }

    internal sealed class ResidentOrderControl : IOrderActorControl,IOrderDraftControl
    {
        private readonly ResidentSimulation residents;
        private readonly ShopSystem shops;
        internal ResidentOrderControl(ResidentSimulation residents,ShopSystem shops){this.residents=residents;this.shops=shops;}
        public bool Exists(string actor)=>residents.Residents.TryRead(actor,out _);
        public bool CanIssue(string actor,out string reason)=>residents.CanTakeDirectedWork(actor,false,out reason) && shops.CanYieldStaffForOrder(actor,out reason);
        public bool CanStart(string actor,out string reason)=>residents.CanTakeDirectedWork(actor,true,out reason);
        public bool CanResume(string actor)=>residents.CanResumeDirectedWork(actor);
        public bool TryPrepare(string actor,out string reason)=>residents.PrepareDirectedWork(actor,out reason);
        public void Finish(string actor)=>residents.EndDirectedWork(actor);
        public void Record(string actor,string detail)=>residents.RecordDirectedOrder(actor,detail);
        public bool CanDraft(string actor,out string reason)=>residents.CanDraftResident(actor,out reason) && shops.CanYieldStaffForOrder(actor,out reason);
        public bool TryPrepareDraft(string actor,out string reason)=>residents.PrepareDraftResident(actor,out reason);
        public void EndDraft(string actor)=>residents.EndDraftResident(actor);
    }
    internal sealed class StationOrderSource : IResumableOrderWorkSource
    {
        private readonly GridWorld world;
        private readonly ResidentSimulation residents;
        private readonly WorldStationWork stations;
        private readonly string kind,caption;
        private readonly Predicate<FacilityDefinition> accepts;
        public string Key { get; }
        internal StationOrderSource(GridWorld world,ResidentSimulation residents,WorldStationWork stations,
            string key,string kind,string caption,Predicate<FacilityDefinition> accepts)
        {this.world=world;this.residents=residents;this.stations=stations;Key=key;this.kind=kind;this.caption=caption;this.accepts=accepts;}
        public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)
        {
            if(target.Kind!="facility" || !world.Facilities.TryGetSnapshot(target.Id,out var station) || !accepts(station.Definition))return;
            string recipe=world.Facilities.TryReadProduction(target.Id,out var order)?order.RecipeKey:null;
            var goal=new OrderTarget(Key,target.Id,recipe);
            Evaluate(actor,goal,out var reason);output.Add(new CharacterOrderOffer(goal,Describe(goal),reason));
        }
        public bool Evaluate(string actor,OrderTarget target,out string reason)
        {
            if(!world.Facilities.TryGetSnapshot(target.Id,out var station) || !accepts(station.Definition))
                reason="작업 대상 시설이 없어졌습니다.";
            else if(!string.IsNullOrEmpty(target.Detail) && (!world.Facilities.TryReadProduction(target.Id,out var order) || order.RecipeKey!=target.Detail))
                reason="선택한 제작 주문이 변경되었습니다.";
            else if(!residents.CanBeginDirectedStation(actor,kind,target.Id,out reason))return false;
            else reason=null;
            return reason==null;
        }
        public bool TryStart(string actor,OrderTarget target,out string reason)=>residents.BeginDirectedStation(actor,kind,target.Id,out reason);
        public bool TryCaptureResume(string actor, OrderTarget target, out string identity)
        {
            if (residents.TryCaptureStationWork(actor, kind, target.Id, out identity)) return true;
            // Version 99 stored deferred production directives without a work identity.
            // Recover only an unambiguous retained batch, never an incoming worker's new assignment.
            if (kind != ResidentWorkKinds.Production || stations.TryGetAssignedStation(actor, out _)) return false;
            foreach (var row in world.Facilities.ReadProductionQueue(target.Id))
            {
                if (row.InProgress == 0 || row.AssignedWorker != null && row.AssignedWorker != actor ||
                    target.Detail != null && row.RecipeKey != target.Detail) continue;
                if (identity != null) { identity = null; return false; }
                identity = row.OrderId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return identity != null;
        }
        public bool CanResumeLater(string actor, OrderTarget target, string identity) => residents.HasResumableStationWork(actor, kind, target.Id, identity);
        public bool TryResume(string actor, OrderTarget target, string identity, out string reason) => residents.BeginResumedStation(actor, kind, target.Id, identity, out reason);
        public bool IsRunning(string actor,OrderTarget target)=>stations.TryGetAssignedStation(actor,out var station) && station==target.Id;
        public bool TryCancel(string actor,OrderTarget target,out string reason)
        {if(IsRunning(actor,target))stations.ReleaseStationClaim(actor);reason=null;return true;}
        public string Describe(OrderTarget target)=>caption;
    }
    internal sealed class GroundOrderSource : IOrderWorkSource
    {
        private readonly WorkforceSimulation workforce;
        public string Key=>"ground";
        internal GroundOrderSource(WorkforceSimulation workforce)=>this.workforce=workforce;
        public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)
        {
            if(target.Kind!="ground")return;
            var goal=new OrderTarget(Key,target.Id);Evaluate(actor,goal,out var reason);
            output.Add(new CharacterOrderOffer(goal,Describe(goal),reason));
        }
        public bool Evaluate(string actor,OrderTarget target,out string reason)=>workforce.CanHaulGroundPile(actor,target.Id,out reason);
        public bool TryStart(string actor,OrderTarget target,out string reason)=>workforce.TryHaulGroundPile(actor,target.Id,out reason);
        public bool IsRunning(string actor,OrderTarget target)=>workforce.IsGroundHauling(actor);
        public bool TryCancel(string actor,OrderTarget target,out string reason)
        {if(!workforce.ResidentWork.InterruptForRoutine(actor)){reason="운반을 중단할 수 없습니다.";return false;}reason=null;return true;}
        public string Describe(OrderTarget target)=>"창고로 우선 운반";
    }
    internal sealed class EquipOrderSource : IOrderWorkSource
    {
        private readonly GridWorld world;
        private readonly ResidentSimulation residents;
        private readonly List<ItemInstanceView> items=new();
        public string Key=>"equip";
        private readonly EquipmentRuntime equipment;
        internal EquipOrderSource(GridWorld world,ResidentSimulation residents,EquipmentRuntime equipment){this.world=world;this.residents=residents;this.equipment=equipment;}
        public void CollectOffers(string actor,OrderObject target,List<CharacterOrderOffer> output)
        {
            if(target.Kind=="facility")
            {
                world.IndividualItems.Collect(IndividualContainerKey.Facility(target.Id),items);
                foreach(var item in items)Add(item.Id);
            }
            else if(target.Kind=="individual")Add(target.Id);
            void Add(string id)
            {
                if(!world.IndividualItems.TryRead(id,out var item))return;
                bool equipment=false;foreach(var definition in world.EquipmentQuery.Definitions)if(definition.Item==item.Item){equipment=true;break;}
                if(!equipment)return;
                var goal=new OrderTarget(Key,id);Evaluate(actor,goal,out var reason);output.Add(new CharacterOrderOffer(goal,Describe(goal),reason));
            }
        }
        public bool Evaluate(string actor,OrderTarget target,out string reason)
        {
            if(world.EquipmentQuery.TryReadTask(actor,out var task))
            {reason=task.Instance==target.Id?null:"진행 중인 다른 착용 지시를 먼저 취소하세요.";return reason==null;}
            var decision=world.EquipmentQuery.EvaluateEquip(actor,target.Id);reason=decision.Reason;return decision.Allowed;
        }
        public bool TryStart(string actor,OrderTarget target,out string reason)
        {
            if(!world.EquipmentQuery.TryReadTask(actor,out _) && !equipment.TryBeginResidentWork(actor,target.Id,out reason))return false;
            if(residents.BeginDirectedEquipment(actor,out reason))return true;
            if(!equipment.TryCancelResidentWork(actor,out var error))reason+=" / 착용 예약 정리 실패: "+error;
            return false;
        }
        public bool IsRunning(string actor,OrderTarget target)=>world.EquipmentQuery.TryReadTask(actor,out var task) && task.Instance==target.Id && residents.IsExecutingEquipmentWork(actor);
        public bool TryCancel(string actor,OrderTarget target,out string reason)
        {if(world.EquipmentQuery.TryReadTask(actor,out var task) && task.Instance==target.Id)return equipment.TryCancelResidentWork(actor,out reason);reason=null;return true;}
        public string Describe(OrderTarget target)
        {
            if(world.IndividualItems.TryRead(target.Id,out var item))
                foreach(var definition in world.EquipmentQuery.Definitions)if(definition.Item==item.Item)return "수거해서 착용 · "+definition.Label;
            return "장비 수거·착용";
        }
    }
}
