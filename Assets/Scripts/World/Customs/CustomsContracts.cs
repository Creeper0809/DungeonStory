using System;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Customs
{
    public sealed class DiningCustomDefinition
    {
        internal readonly string Id, Label, Knowledge, Activity, Narration;
        internal readonly RoomArrangementRequirements Room;
        internal readonly double Seconds;
        internal readonly ResidentActivityKind Kind;
        internal readonly MoodEffectDefinition Mood;
        public DiningCustomDefinition(string id, string label, string knowledge, string activity, RoomArrangementRequirements room, double seconds, MoodEffectDefinition mood, string narration, ResidentActivityKind kind = ResidentActivityKind.Consumption)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(knowledge) || string.IsNullOrWhiteSpace(activity) ||
                room == null || !double.IsFinite(seconds) || seconds <= 0 || mood == null || string.IsNullOrWhiteSpace(narration)) throw new ArgumentException("Invalid dining custom.");
            if (!Enum.IsDefined(typeof(ResidentActivityKind), kind)) throw new ArgumentException("Invalid activity kind.");
            Kind=kind;
            Id=id; Label=label; Knowledge=knowledge; Activity=activity; Room=room; Seconds=seconds; Mood=mood; Narration=narration;
        }
    }
    public sealed class ObservationDefinition
    {
        internal readonly string Id, Label, Knowledge, BodyPlan, ActionKey, ObserverText, CaptiveText, ActivityId;
        internal readonly RoomArrangementRequirements Room;
        internal readonly double Seconds, Favor;
        internal readonly ResidentActivityKind Kind;
        internal readonly int Capacity, MaximumDistance;
        internal readonly MoodEffectDefinition ObserverMood, CaptiveMood;
        public ObservationDefinition(string id, string label, string knowledge, string bodyPlan, RoomArrangementRequirements room, string actionKey,
            double seconds, int capacity, double favor, MoodEffectDefinition observerMood, MoodEffectDefinition captiveMood, string observerText, string captiveText, int maximumDistance = 3, string activityId = null, ResidentActivityKind kind = ResidentActivityKind.Consumption)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(knowledge) || string.IsNullOrWhiteSpace(bodyPlan) ||
                string.IsNullOrWhiteSpace(actionKey) || room == null || !double.IsFinite(seconds) || seconds <= 0 || capacity < 1 || !double.IsFinite(favor) || favor < 0 ||
                observerMood == null || captiveMood == null || maximumDistance<1 || string.IsNullOrWhiteSpace(observerText) || string.IsNullOrWhiteSpace(captiveText)) throw new ArgumentException("Invalid observation.");
            Id=id; Label=label; Knowledge=knowledge; BodyPlan=bodyPlan; Room=room; ActionKey=actionKey; Seconds=seconds; Capacity=capacity; Favor=favor;
            ObserverMood=observerMood; CaptiveMood=captiveMood; ObserverText=observerText; CaptiveText=captiveText;
            MaximumDistance=maximumDistance;
            if (!Enum.IsDefined(typeof(ResidentActivityKind), kind)) throw new ArgumentException("Invalid activity kind.");
            Kind=kind; ActivityId=activityId;
        }
    }
    public readonly struct ObservedActivity
    {
        public readonly string Character, Facility, ActivityId;
        public readonly CellCoord Cell;
        public readonly long Serial;
        public readonly double Remaining;
        public readonly ResidentActivityKind Kind;
        public ObservedActivity(string character,string facility,CellCoord cell,long serial,double remaining,string activityId,ResidentActivityKind kind)
        {
            if (!Enum.IsDefined(typeof(ResidentActivityKind),kind) || string.IsNullOrWhiteSpace(character) ||
                string.IsNullOrWhiteSpace(facility) || string.IsNullOrWhiteSpace(activityId) || serial<=0 || !double.IsFinite(remaining) || remaining<0)
                throw new ArgumentException("Invalid observed activity.");
            Character=character; Facility=facility; Cell=cell; Serial=serial; Remaining=remaining; ActivityId=activityId; Kind=kind;
        }
    }
    public readonly struct ObservationOffer
    {
        public readonly string Id, ActionKey, Label;
        public readonly CellCoord Cell;
        internal ObservationOffer(string id,string actionKey,string label,CellCoord cell) { Id=id; ActionKey=actionKey; Label=label; Cell=cell; }
    }
    public readonly struct CustomPracticeView
    {
        public readonly string Label;
        public readonly double Elapsed, Duration;
        internal CustomPracticeView(string label,double elapsed,double duration) { Label=label; Elapsed=elapsed; Duration=duration; }
    }
    public interface ICustomsQuery
    {
        bool TryReadPractice(string actor, out CustomPracticeView view);
        bool TryReadObservation(string actor, out CustomPracticeView view);
    }
    public interface ICustomsWorld
    {
        bool Knows(string knowledge);
        bool RoomMatches(string facility, RoomArrangementRequirements requirements);
        bool UsesBody(string character,string bodyPlan);
        int ActivityCount { get; }
        bool TryReadActivity(int index,out ObservedActivity activity);
        bool TryReadActivity(string character,out ObservedActivity activity);
        bool TryFindWatchingPlace(string character,CellCoord origin,in ObservedActivity activity,int maximumDistance,Func<CellCoord,long?> routeCost,Predicate<CellCoord> available,out CellCoord cell,out long cost);
        bool CanWatch(string observer,CellCoord cell,in ObservedActivity activity,int maximumDistance);
        bool HasExperienced(string actor,string experience);
        bool CreditExperience(string actor,string experience,double favor);
        bool ApplyMood(string actor,string source,MoodEffectDefinition effect);
        void Record(string actor,string text,CellCoord cell);
    }
    [Serializable] public sealed class CustomsCheckpoint
    { public SavedCustomPractice[] practices; public SavedObservation[] observations; }
    [Serializable] public sealed class SavedCustomPractice
    { public string actor, custom, facility, item; public double elapsed; }
    [Serializable] public sealed class SavedObservation
    { public string actor, definition, subject, facility, activity; public ResidentActivityKind kind; public long serial; public int x,y; public double elapsed; }
}
