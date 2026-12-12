using System;
using System.Collections.Generic;

namespace DungeonStory.World.Calendar
{
    public readonly struct SeasonDefinition
    {
        public string Id { get; }
        public string Name { get; }
        public int Days { get; }
        public double Temperature { get; }
        public double DaylightHours { get; }
        public SeasonDefinition(string id, string name, int days, double temperature, double daylightHours)
        {
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name) || days < 1 || days > 366 ||
                !double.IsFinite(temperature) || temperature < -100 || temperature > 100 ||
                !double.IsFinite(daylightHours) || daylightHours < 2 || daylightHours > 22)
                throw new ArgumentException("Invalid calendar season.");
            Id = id; Name = name; Days = days; Temperature = temperature; DaylightHours = daylightHours;
        }
    }

    public sealed class CalendarDefinition
    {
        private readonly SeasonDefinition[] seasons;
        public double SecondsPerDay { get; }
        public double StartHour { get; }
        public double DailyTemperatureSwing { get; }
        public double NightLight { get; }
        public double DayLight { get; }
        public int DaysPerYear { get; }
        public int SeasonCount => seasons.Length;
        public SeasonDefinition GetSeason(int index) => seasons[index];
        public CalendarDefinition(double secondsPerDay, double startHour, double dailyTemperatureSwing,
            double nightLight, double dayLight, IReadOnlyList<SeasonDefinition> seasons)
        {
            if (!double.IsFinite(secondsPerDay) || secondsPerDay < 1 || secondsPerDay > 86400 ||
                !double.IsFinite(startHour) || startHour < 0 || startHour >= 24 ||
                !double.IsFinite(dailyTemperatureSwing) || dailyTemperatureSwing < 0 || dailyTemperatureSwing > 30 ||
                !double.IsFinite(nightLight) || !double.IsFinite(dayLight) || nightLight < 0 || dayLight > 100 || dayLight <= nightLight ||
                seasons == null || seasons.Count == 0 || seasons.Count > 24)
                throw new ArgumentException("Invalid calendar definition.");
            this.seasons = new SeasonDefinition[seasons.Count];
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < seasons.Count; i++)
            {
                var season = seasons[i];
                if (season.Id == null || !ids.Add(season.Id)) throw new ArgumentException("Missing or duplicate calendar season.");
                this.seasons[i] = season; DaysPerYear += season.Days;
            }
            SecondsPerDay = secondsPerDay; StartHour = startHour; DailyTemperatureSwing = dailyTemperatureSwing;
            NightLight = nightLight; DayLight = dayLight;
        }
    }

    public readonly struct CalendarReading
    {
        public bool Enabled { get; }
        public long Minute { get; }
        public int Year { get; }
        public string SeasonId { get; }
        public string SeasonName { get; }
        public int Day { get; }
        public int Hour { get; }
        public int MinuteOfHour { get; }
        public float Daylight { get; }
        public float DaylightHours { get; }
        public float OutdoorTemperature { get; }
        public float OutdoorLight { get; }
        internal CalendarReading(long minute, int year, SeasonDefinition season, int day, float daylight, float temperature, float light, float daylightHours)
        {
            Enabled = true; Minute = minute; Year = year; SeasonId = season.Id; SeasonName = season.Name;
            Day = day; Hour = (int)(minute % 1440 / 60); MinuteOfHour = (int)(minute % 60);
            Daylight = daylight; OutdoorTemperature = temperature; OutdoorLight = light;
            DaylightHours = daylightHours;
        }
    }

    [Serializable] public sealed class SavedCalendarSeason
    {
        public string id, name;
        public int days;
        public double temperature, daylightHours;
    }
    [Serializable] public sealed class CalendarCheckpoint
    {
        public bool enabled;
        public double elapsedSeconds, secondsPerDay, startHour, dailyTemperatureSwing, nightLight, dayLight;
        public SavedCalendarSeason[] seasons;
    }
}
