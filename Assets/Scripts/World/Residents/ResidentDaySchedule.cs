using System;

namespace DungeonStory.World.Residents
{
    public enum ResidentScheduleSlot { Anything, Work, Leisure, Sleep }

    // Immutable plan; changing a range validates the entire command before replacing it.
    internal sealed class ResidentDaySchedule
    {
        private readonly ResidentScheduleSlot[] hours;
        internal static readonly ResidentDaySchedule Default = new(DefaultHours());
        internal static ResidentScheduleSlot[] DefaultHours()
        {
            var result = new ResidentScheduleSlot[24];
            for (int h = 0; h < 24; h++) result[h] = h < 6 || h >= 22 ? ResidentScheduleSlot.Sleep :
                h >= 8 && h < 18 ? ResidentScheduleSlot.Work : ResidentScheduleSlot.Leisure;
            return result;
        }
        internal ResidentDaySchedule(ResidentScheduleSlot[] hours)
        {
            if (hours == null || hours.Length != 24) throw new ArgumentException("A daily schedule requires 24 hours.");
            foreach (var slot in hours) if (!Valid(slot)) throw new ArgumentException("Invalid daily schedule slot.");
            this.hours = (ResidentScheduleSlot[])hours.Clone();
        }
        internal static bool Valid(ResidentScheduleSlot slot) => slot >= ResidentScheduleSlot.Anything && slot <= ResidentScheduleSlot.Sleep;
        internal ResidentScheduleSlot At(int hour) => hours[hour];
        internal ResidentScheduleSlot[] Capture() => (ResidentScheduleSlot[])hours.Clone();
        internal ResidentDaySchedule Change(int start, int count, ResidentScheduleSlot slot)
        {
            var next = Capture();
            for (int i = 0; i < count; i++) next[(start + i) % 24] = slot;
            return new ResidentDaySchedule(next);
        }
        internal static bool Allows(ResidentScheduleSlot plan, ResidentScheduleSlot activity) => activity switch
        {
            ResidentScheduleSlot.Work => plan == ResidentScheduleSlot.Anything || plan == ResidentScheduleSlot.Work,
            ResidentScheduleSlot.Leisure => plan == ResidentScheduleSlot.Anything || plan == ResidentScheduleSlot.Leisure,
            _ => true // Self care always remains available.
        };
    }
}
