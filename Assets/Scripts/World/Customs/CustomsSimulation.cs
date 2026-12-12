using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Customs
{
    public sealed class CustomsSimulation : IResidentActivityCustoms
    {
        private sealed class Practice
        { internal string Actor, Facility, Item; internal DiningCustomDefinition Definition; internal double Elapsed; }
        private sealed class Watching
        { internal string Actor, Id; internal ObservationDefinition Definition; internal ObservedActivity Activity; internal CellCoord Cell; internal double Elapsed; }
        private sealed class Query : ICustomsQuery
        {
            private readonly CustomsSimulation owner;
            internal Query(CustomsSimulation owner) => this.owner=owner;
            public bool TryReadPractice(string actor,out CustomPracticeView view)
            {
                view=default;
                if (!owner.practices.TryGetValue(actor,out var state)) return false;
                view=new CustomPracticeView(state.Definition.Label,state.Elapsed,state.Definition.Seconds); return true;
            }
            public bool TryReadObservation(string actor,out CustomPracticeView view)
            {
                view=default;
                if (!owner.watching.TryGetValue(actor,out var state)) return false;
                view=new CustomPracticeView(state.Definition.Label,state.Elapsed,state.Definition.Seconds); return true;
            }
        }
        private readonly ICustomsWorld world;
        private readonly Predicate<CellCoord> availablePlace;
        private readonly Dictionary<string,Practice> practices=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Watching> watching=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Watching> offers=new(StringComparer.Ordinal);
        private readonly List<Watching> finished=new();
        private DiningCustomDefinition[] customs=Array.Empty<DiningCustomDefinition>();
        private ObservationDefinition[] observations=Array.Empty<ObservationDefinition>();
        public ICustomsQuery Customs { get; }
        public event Action<string,string,string> ObservationCompleted;
        public CustomsSimulation(ICustomsWorld world) { this.world=world ?? throw new ArgumentNullException(nameof(world)); Customs=new Query(this); availablePlace=cell=>!ReservedPlace(cell); }
        public void Configure(DiningCustomDefinition[] customs,ObservationDefinition[] observations)
        {
            if (practices.Count!=0 || watching.Count!=0) throw new InvalidOperationException("Cannot replace active customs.");
            var keys=new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in customs ?? throw new ArgumentNullException(nameof(customs)))
                if (value==null || !keys.Add(value.Id)) throw new ArgumentException("Duplicate or missing custom.");
            keys.Clear();
            foreach (var value in observations ?? throw new ArgumentNullException(nameof(observations)))
                if (value==null || !keys.Add(value.Id)) throw new ArgumentException("Duplicate or missing observation.");
            this.customs=(DiningCustomDefinition[])customs.Clone(); this.observations=(ObservationDefinition[])observations.Clone();
        }
        public void CopyDefinitionsTo(CustomsSimulation other) => other.Configure(customs,observations);

        ////////// API: activity practice. The caller retains the actual activity reservation. /////////
        bool IResidentActivityCustoms.Advance(ResidentActivityKind kind,string actor,string activity,string facility,string item,CellCoord cell,double seconds,out string label)
        {
            RequireTime(seconds); label=null;
            if (practices.TryGetValue(actor,out var current) && (current.Facility!=facility || current.Item!=item || current.Definition.Activity!=activity || current.Definition.Kind!=kind))
            { practices.Remove(actor); current=null; }
            if (current==null)
            {
                foreach (var definition in customs)
                {
                    if (definition.Kind!=kind || definition.Activity!=activity || !world.Knows(definition.Knowledge) || !world.RoomMatches(facility,definition.Room)) continue;
                    current=new Practice {Actor=actor,Facility=facility,Item=item,Definition=definition}; practices.Add(actor,current); break;
                }
            }
            if (current==null) return false;
            if (!world.RoomMatches(facility,current.Definition.Room)) { practices.Remove(actor); return false; }
            current.Elapsed=Math.Min(current.Definition.Seconds,current.Elapsed+seconds);
            label=current.Definition.Label;
            return current.Elapsed+1e-9<current.Definition.Seconds;
        }
        void IResidentActivityCustoms.Complete(string actor,CellCoord cell)
        {
            if (!practices.Remove(actor,out var state) || state.Elapsed+1e-9<state.Definition.Seconds) return;
            if (!world.RoomMatches(state.Facility,state.Definition.Room)) return;
            if (!world.ApplyMood(actor,"custom/"+state.Definition.Id,state.Definition.Mood)) throw new InvalidOperationException("Cannot apply completed activity custom.");
            world.Record(actor,state.Definition.Narration,cell);
        }
        void IResidentActivityCustoms.Cancel(string actor) => practices.Remove(actor);

        ////////// API: an actual visitor selects, walks to and watches an ongoing activity. /////////
        public bool TryOfferObservation(string actor,CellCoord origin,Func<CellCoord,long?> routeCost,out ObservationOffer offer)
        {
            offer=default; offers.Remove(actor);
            if (watching.ContainsKey(actor) || observations.Length==0 || routeCost==null) return false;
            Watching best=null; long lowest=long.MaxValue;
            foreach (var definition in observations)
            {
                if (!world.Knows(definition.Knowledge) || world.HasExperienced(actor,definition.Id)) continue;
                for (int i=0;i<world.ActivityCount;i++)
                {
                    if (!world.TryReadActivity(i,out var activityState) || activityState.Remaining+1e-9<definition.Seconds || !Eligible(definition,in activityState) || AtCapacity(definition,in activityState)) continue;
                    if (!world.TryFindWatchingPlace(actor,origin,in activityState,definition.MaximumDistance,routeCost,availablePlace,out var cell,out long cost) || cost>=lowest) continue;
                    lowest=cost; best=new Watching {Actor=actor,Id=definition.Id+"/"+activityState.Character+"/"+activityState.Kind+"/"+activityState.Serial,Definition=definition,Activity=activityState,Cell=cell};
                }
            }
            if (best==null) return false;
            offers.Add(actor,best); offer=Offer(best); return true;
        }
        public bool TryStartObservation(string actor,string offerId)
        {
            if (!offers.Remove(actor,out var offered) || watching.ContainsKey(actor) || OfferId(offered)!=offerId ||
                world.HasExperienced(actor,offered.Definition.Id) || !Live(offered,out _) || AtCapacity(offered.Definition,in offered.Activity) || ReservedPlace(offered.Cell)) return false;
            watching.Add(actor,offered); return true;
        }
        public bool TryReadObservation(string actor,out ObservationOffer offer)
        {
            offer=default;
            if (!watching.TryGetValue(actor,out var state)) return false;
            if (!Live(state,out _)) { watching.Remove(actor); return false; }
            offer=Offer(state); return true;
        }
        public void AdvanceObservation(string actor,CellCoord cell,bool arrived,double seconds)
        {
            RequireTime(seconds);
            if (!watching.TryGetValue(actor,out var state)) return;
            if (!Live(state,out var activityState)) { watching.Remove(actor); return; }
            if (!arrived || cell!=state.Cell) return;
            if (!world.CanWatch(actor,cell,in activityState,state.Definition.MaximumDistance)) { watching.Remove(actor); return; }
            state.Elapsed=Math.Min(state.Definition.Seconds,state.Elapsed+seconds);
        }
        public void CancelObservation(string actor) { watching.Remove(actor); offers.Remove(actor); }
        public void CompleteActivity(ResidentActivityKind kind,string activity,string subject,string facility,long serial,CellCoord cell)
        {
            finished.Clear();
            foreach (var state in watching.Values)
                if (state.Activity.Kind==kind && state.Activity.ActivityId==activity && state.Activity.Character==subject && state.Activity.Serial==serial && state.Activity.Facility==facility) finished.Add(state);
            bool recordedSubject=false;
            foreach (var state in finished)
            {
                watching.Remove(state.Actor);
                var definition=state.Definition;
                if (state.Elapsed+1e-9<definition.Seconds || !Eligible(definition,in state.Activity) || !world.CanWatch(state.Actor,state.Cell,in state.Activity,definition.MaximumDistance)) continue;
                if (!world.CreditExperience(state.Actor,definition.Id,definition.Favor)) continue;
                string source="observation/"+kind+"/"+subject+"/"+serial+"/"+definition.Id;
                if (!world.ApplyMood(state.Actor,source,definition.ObserverMood) || !world.ApplyMood(subject,source,definition.CaptiveMood))
                    throw new InvalidOperationException("A completed observation has no character mood owner.");
                world.Record(state.Actor,definition.ObserverText,state.Cell);
                if (!recordedSubject) { world.Record(subject,definition.CaptiveText,cell); recordedSubject=true; }
                ObservationCompleted?.Invoke(state.Actor,facility,definition.Id);
            }
            finished.Clear();
        }
        private bool Eligible(ObservationDefinition definition,in ObservedActivity activityState) =>
            definition.Kind==activityState.Kind && (definition.ActivityId==null || definition.ActivityId==activityState.ActivityId) && world.UsesBody(activityState.Character,definition.BodyPlan) && world.RoomMatches(activityState.Facility,definition.Room);
        private bool Live(Watching state,out ObservedActivity activityState) => world.TryReadActivity(state.Activity.Character,out activityState) && activityState.Kind==state.Activity.Kind && activityState.ActivityId==state.Activity.ActivityId && activityState.Serial==state.Activity.Serial && activityState.Facility==state.Activity.Facility && Eligible(state.Definition,in activityState);
        private bool AtCapacity(ObservationDefinition definition,in ObservedActivity activityState)
        {
            int count=0;
            foreach (var state in watching.Values) if (state.Definition==definition && state.Activity.Character==activityState.Character && state.Activity.Kind==activityState.Kind && state.Activity.Serial==activityState.Serial) count++;
            return count>=definition.Capacity;
        }
        private bool ReservedPlace(CellCoord cell)
        { foreach (var state in watching.Values) if (state.Cell==cell) return true; return false; }
        private static string OfferId(Watching state) => state.Id;
        private static ObservationOffer Offer(Watching state) => new(OfferId(state),state.Definition.ActionKey,state.Definition.Label,state.Cell);
        private static void RequireTime(double seconds) { if (!double.IsFinite(seconds) || seconds<0) throw new ArgumentOutOfRangeException(nameof(seconds)); }

        ////////// Checkpoint: only active progress; inventory remains in its owner. /////////
        public CustomsCheckpoint Capture()
        {
            finished.Clear();
            foreach (var state in watching.Values) if (!Live(state,out _)) finished.Add(state);
            foreach (var state in finished) watching.Remove(state.Actor);
            finished.Clear();
            var result=new CustomsCheckpoint {practices=new SavedCustomPractice[practices.Count],observations=new SavedObservation[watching.Count]}; int i=0;
            foreach (var row in practices.Values) result.practices[i++]=new SavedCustomPractice {actor=row.Actor,custom=row.Definition.Id,facility=row.Facility,item=row.Item,elapsed=row.Elapsed};
            i=0;
            foreach (var row in watching.Values) result.observations[i++]=new SavedObservation {actor=row.Actor,definition=row.Definition.Id,subject=row.Activity.Character,kind=row.Activity.Kind,activity=row.Activity.ActivityId,facility=row.Activity.Facility,serial=row.Activity.Serial,x=row.Cell.X,y=row.Cell.Y,elapsed=row.Elapsed};
            return result;
        }
        public void Restore(CustomsCheckpoint saved)
        {
            if (saved==null) return;
            var restoredPractices=new Dictionary<string,Practice>(StringComparer.Ordinal);
            var restoredWatching=new Dictionary<string,Watching>(StringComparer.Ordinal);
            foreach (var row in saved.practices ?? Array.Empty<SavedCustomPractice>())
            {
                var definition=row==null?null:Array.Find(customs,d=>d.Id==row.custom);
                if (definition==null || string.IsNullOrWhiteSpace(row.actor) || string.IsNullOrWhiteSpace(row.facility) || (definition.Kind==ResidentActivityKind.Consumption && string.IsNullOrWhiteSpace(row.item)) ||
                    !double.IsFinite(row.elapsed) || row.elapsed<0 || row.elapsed>definition.Seconds || !restoredPractices.TryAdd(row.actor,
                        new Practice {Actor=row.actor,Facility=row.facility,Item=row.item,Definition=definition,Elapsed=row.elapsed})) throw new ArgumentException("Invalid saved activity practice.");
            }
            foreach (var row in saved.observations ?? Array.Empty<SavedObservation>())
            {
                var definition=row==null?null:Array.Find(observations,d=>d.Id==row.definition);
                if (definition==null || string.IsNullOrWhiteSpace(row.actor) || !double.IsFinite(row.elapsed) || row.elapsed<0 || row.elapsed>definition.Seconds ||
                    !world.TryReadActivity(row.subject,out var activityState) || activityState.Kind!=row.kind || activityState.ActivityId!=row.activity || activityState.Serial!=row.serial || activityState.Facility!=row.facility ||
                    !Eligible(definition,in activityState) || !restoredWatching.TryAdd(row.actor,new Watching {Actor=row.actor,Id=definition.Id+"/"+row.subject+"/"+row.kind+"/"+row.serial,Definition=definition,Activity=activityState,Cell=new CellCoord(row.x,row.y),Elapsed=row.elapsed}))
                    throw new ArgumentException("Invalid saved activity observation.");
            }
            var places=new HashSet<CellCoord>();
            foreach (var row in restoredWatching.Values)
            {
                if (!places.Add(row.Cell)) throw new ArgumentException("Duplicate observation place.");
                int count=0;
                foreach (var other in restoredWatching.Values)
                    if (row.Definition==other.Definition && row.Activity.Character==other.Activity.Character && row.Activity.Serial==other.Activity.Serial) count++;
                if (count>row.Definition.Capacity) throw new ArgumentException("Observation capacity exceeded.");
            }
            practices.Clear(); foreach (var pair in restoredPractices) practices.Add(pair.Key,pair.Value);
            watching.Clear(); foreach (var pair in restoredWatching) watching.Add(pair.Key,pair.Value); offers.Clear();
        }
    }
}
