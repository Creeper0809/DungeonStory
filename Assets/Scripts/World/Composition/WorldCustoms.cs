using System;
using DungeonStory.World.Content;
using DungeonStory.World.Customs;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private CustomsSimulation customs;
        public ICustomsQuery Customs => customs.Customs;
        internal void ConfigureCustoms(DiningCultureCatalogSO catalog,ContentRelations relations, Predicate<ResidentActivitySO> registeredActivity) => catalog?.Configure(customs,relations,registeredActivity);
        private void InitializeCustoms()
        {
            customs=new CustomsSimulation(new CustomsWorld(this));
            residentSimulation.BindActivityCustoms(customs);
            custody.ConfigureMeals(FacilitySimulation.CreateCaptiveMealSupply(
                (string actor,string item,bool urgent,out string activity)=>residentSimulation.TrySelectServing(actor,item,Facilities.MatchesItem,urgent,out activity),
                (actor,item,activity)=>residentSimulation.ConsumeSelectedServing(actor,item,activity,Facilities.MatchesItem),
                (item,activity)=>residentSimulation.SupportsServing(item,Facilities.MatchesItem,activity)));
            custody.MealCompleted += meal=>customs.CompleteActivity(ResidentActivityKind.Consumption,meal.ActivityId,meal.CharacterId,meal.PrisonId,meal.Serial,meal.Cell);
            Residents.ActivityCompleted += (kind,actor,activity,facility,serial,cell)=>customs.CompleteActivity(kind,activity,actor,facility,serial,cell);
            ShopSimulation.ConfigureExperiences(new CustomExperiences(customs));
            customs.ObservationCompleted += (actor,facility,definition)=>quests.RecordActivityObservation(new Quests.Integration.QuestFact(actor,facility,definition,1));
        }
        private sealed class CustomExperiences : ICustomerExperiences
        {
            private readonly CustomsSimulation customs;
            internal CustomExperiences(CustomsSimulation customs)=>this.customs=customs;
            public bool TryOffer(string actor,CellCoord origin,Func<CellCoord,long?> routeCost,out CustomerExperience offer)
            {
                bool found=customs.TryOfferObservation(actor,origin,routeCost,out var value);
                offer=found?new CustomerExperience(value.Id,value.ActionKey,value.Label,value.Cell):default; return found;
            }
            public bool TryStart(string actor,in CustomerExperience offer)=>customs.TryStartObservation(actor,offer.Id);
            public bool TryReadActive(string actor,out CustomerExperience offer)
            {
                bool found=customs.TryReadObservation(actor,out var value);
                offer=found?new CustomerExperience(value.Id,value.ActionKey,value.Label,value.Cell):default; return found;
            }
            public void Advance(string actor,CellCoord cell,bool arrived,double seconds)=>customs.AdvanceObservation(actor,cell,arrived,seconds);
            public void Cancel(string actor)=>customs.CancelObservation(actor);
        }
        private sealed class CustomsWorld : ICustomsWorld
        {
            private readonly GridWorld world;
            internal CustomsWorld(GridWorld world)=>this.world=world;
            public bool Knows(string key)=>world.Research.HasKnowledge(key);
            public bool RoomMatches(string facility,RoomArrangementRequirements requirements)=>world.RoomArrangements.Evaluate(facility,requirements).Satisfied;
            public bool UsesBody(string actor,string body)=>world.Bodies.UsesBodyPlan(actor,body);
            public int ActivityCount=>world.Captivity.Prisoners.Count + world.Residents.EnrolledResidents.Count;
            public bool TryReadActivity(int index,out ObservedActivity activity)
            {
                int captives=world.Captivity.Prisoners.Count;
                return index<captives ? Read(world.Captivity.Prisoners[index],out activity) :
                    ReadResident(world.Residents.EnrolledResidents[index-captives],out activity);
            }
            public bool TryReadActivity(string actor,out ObservedActivity activity)
            {
                if (world.Captivity.TryRead(actor,out var captive)) return Read(captive,out activity);
                return ReadResident(actor,out activity);
            }
            private bool ReadResident(string actor,out ObservedActivity activity)
            {
                activity=default;
                if (!world.Residents.TryRead(actor,out var resident) || !resident.UsingFacility || resident.ActivitySerial<=0 ||
                    string.IsNullOrEmpty(resident.TargetId) || !world.Construction.Workforce.TryReadWorker(actor,out var worker)) return false;
                double duration=resident.FacilityUseDuration;
                if (!(duration>0)) return false;
                activity=new ObservedActivity(actor,resident.TargetId,worker.Cell,resident.ActivitySerial,
                    Math.Max(0,duration-resident.FacilityUseSeconds),resident.ActivityId,ResidentActivityKind.FacilityUse);
                return true;
            }
            private static bool Read(CaptiveView view,out ObservedActivity meal)
            {
                meal=default;
                if (!view.IsEating || view.IsDowned || !view.IsConscious || view.InTransit) return false;
                meal=new ObservedActivity(view.CharacterId,view.PrisonId,view.Cell,view.MealSerial,view.MealDuration-view.MealElapsed,view.MealActivityId,ResidentActivityKind.Consumption); return true;
            }
            public bool TryFindWatchingPlace(string actor,CellCoord origin,in ObservedActivity meal,int maximumDistance,Func<CellCoord,long?> routeCost,Predicate<CellCoord> available,out CellCoord cell,out long cost)
            {
                cell=default; cost=long.MaxValue;
                // Observation uses reachable neighboring floor cells in the actual room, never a distant virtual seat.
                for (int offset=-maximumDistance;offset<=maximumDistance;offset++)
                {
                    if (offset==0) continue;
                    var candidate=new CellCoord(meal.Cell.X+offset,meal.Cell.Y);
                    if (!world.Grid.Contains(candidate) || !available(candidate) || !world.Navigation.CanOccupy(candidate,defaultActorTraversal) ||
                        !world.Rooms.AreInSameRoom(candidate,meal.Cell)) continue;
                    var route=routeCost(candidate);
                    if (!route.HasValue || route.Value>=cost) continue;
                    cell=candidate; cost=route.Value;
                }
                return cost!=long.MaxValue;
            }
            public bool CanWatch(string actor,CellCoord cell,in ObservedActivity meal,int maximumDistance)
            {
                if (!world.Rooms.AreInSameRoom(cell,meal.Cell) || Math.Abs(cell.X-meal.Cell.X)>maximumDistance || cell.Y!=meal.Cell.Y) return false;
                if (!world.actors.TryFind(actor,out var person) || person.IsDowned) return false;
                foreach (var customer in world.Shops.Customers)
                    if (customer.CharacterId==actor && customer.Cell==cell)
                        return !world.Bodies.TryReadVitals(actor,out var vitals)||vitals.IsConscious;
                return false;
            }
            public bool HasExperienced(string actor,string experience)=>world.PatronVisits.HasCompletedExperience(actor,experience);
            public bool CreditExperience(string actor,string experience,double favor)=>world.PatronVisits.TryCompleteExperience(actor,experience,favor);
            public bool ApplyMood(string actor,string source,MoodEffectDefinition effect)=>world.Residents.TryApplyMoodEffect(actor,source,effect,out _);
            public void Record(string actor,string text,CellCoord cell)=>world.residentSimulation.RecordCharacterExperience(actor,text,cell);
        }
    }
}
