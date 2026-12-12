using System;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        internal Func<int> ReadDayHour;
        private int scheduleHour = -1;
        public ResidentScheduleSlot ScheduleAt(string id, int hour)
        {
            if (hour < 0 || hour >= 24) throw new ArgumentOutOfRangeException(nameof(hour));
            if (id == null || !agents.TryGetValue(id, out var actor)) throw new ArgumentException("Unknown resident.", nameof(id));
            return actor.Schedule.At(hour);
        }
        public bool TrySetSchedule(string id, int startHour, int hours, ResidentScheduleSlot slot)
        {
            if (advancing || id == null || !agents.TryGetValue(id, out var actor) || startHour < 0 || startHour >= 24 ||
                hours < 1 || hours > 24 || !ResidentDaySchedule.Valid(slot)) return false;
            actor.Schedule = actor.Schedule.Change(startHour, hours, slot);
            actor.Retry = 0;
            WorkSettingsRevision++;
            return true;
        }
        private int DayHour => advancing ? scheduleHour : ReadDayHour?.Invoke() ?? -1;
        private ResidentScheduleSlot Plan(ResidentAgent actor) { int hour = DayHour; return hour < 0 ? ResidentScheduleSlot.Anything : actor.Schedule.At(hour); }
        internal bool FreeTimeFor(ResidentAgent actor) => DayHour < 0 ? IsFreeTime :
            Plan(actor) == ResidentScheduleSlot.Anything || Plan(actor) == ResidentScheduleSlot.Leisure;
        private bool AllowsScheduled(ResidentAgent actor, ResidentExecutor executor) => DayHour < 0 || ResidentDaySchedule.Allows(Plan(actor), executor.ScheduleCategory);
        private bool PrefersScheduled(ResidentAgent actor, ResidentActivity activity) => DayHour >= 0 &&
            Plan(actor) != ResidentScheduleSlot.Anything && Plan(actor) == activity.Executor.ScheduleCategory && activity.Executor.WantsScheduledActivity(actor);
        private bool RanksForSchedule(int next, int previous)
        {
            if (previous < 0) return true;
            if (preferredSurvival[next] != preferredSurvival[previous]) return preferredSurvival[next];
            if (preferredSchedule[next] != preferredSchedule[previous]) return preferredSchedule[next];
            return routine.Activities[next].RanksAbove(preferredSurvival[next], decisionScores[next], routine.Activities[previous], preferredSurvival[previous], decisionScores[previous]);
        }
        private void ApplySchedule(ResidentAgent actor)
        {
            var plan = Plan(actor);
            if (actor.LastSchedule != plan) { actor.Retry = 0; actor.LastSchedule = plan; }
            if (actor.Activity == null || AllowsScheduled(actor, actor.Activity.Executor) || actor.Responding ||
                actor.Mood.Fixation != null || actor.Partner?.Mood.Episode?.Kind == ResidentBreakdownKind.LeisureFixation || actor.ReceivingAssistedRest || actor.Worker.HasCargo || DirectedWork?.BlocksRoutine(actor.Id) == true) return;
            var context = new ResidentDecisionContext(actor.Needs, FreeTimeFor(actor), false);
            if (actor.Activity.PrefersCare(in context) || !actor.Worker.CanYieldForCare || !Workers.InterruptForRoutine(actor.Id)) return;
            EndActivity(actor);
            actor.Retry = 0;
        }
    }
}
