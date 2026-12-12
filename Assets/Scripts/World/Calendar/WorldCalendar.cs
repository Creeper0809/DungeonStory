using System;

namespace DungeonStory.World.Calendar
{
    public sealed class WorldCalendar
    {
        // Bounds keep integer calendar arithmetic and double-second progress meaningful.
        private const double MaximumSeconds = 1e9;
        private CalendarDefinition definition;
        private double elapsed;
        private long sampledMinute = -1;
        private CalendarReading reading;
        private readonly double minimumTemperature, maximumTemperature;
        public WorldCalendar(double minimumTemperature, double maximumTemperature)
        {
            if (!double.IsFinite(minimumTemperature) || !double.IsFinite(maximumTemperature) || minimumTemperature >= maximumTemperature)
                throw new ArgumentException("Invalid calendar climate limits.");
            this.minimumTemperature = minimumTemperature; this.maximumTemperature = maximumTemperature;
        }
        private void ValidateClimate(CalendarDefinition value)
        {
            for (int i = 0; i < value.SeasonCount; i++)
            {
                double temperature = value.GetSeason(i).Temperature;
                if (temperature - value.DailyTemperatureSwing < minimumTemperature || temperature + value.DailyTemperatureSwing > maximumTemperature)
                    throw new ArgumentException("Calendar temperature cycle exceeds the world's climate range.");
            }
        }
        public double SecondsUntilNextMinute => definition == null ? double.PositiveInfinity :
            Math.Max(1e-7, (Read().Minute + 1) * (definition.SecondsPerDay / 1440) - definition.StartHour * (definition.SecondsPerDay / 24) - elapsed);

        public void Configure(CalendarDefinition value)
        {
            if (definition != null || elapsed != 0) throw new InvalidOperationException("Calendar is already configured.");
            if (value == null) throw new ArgumentNullException(nameof(value));
            ValidateClimate(value);
            definition = value;
            sampledMinute = -1;
        }
        public void ValidateAdvance(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0 || (definition != null && elapsed + seconds > MaximumSeconds))
                throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        public void Advance(double seconds)
        {
            ValidateAdvance(seconds);
            if (definition != null) elapsed += seconds;
        }
        public CalendarReading Read()
        {
            if (definition == null) return default;
            double totalDays = elapsed / definition.SecondsPerDay + definition.StartHour / 24;
            long minute = (long)Math.Floor(totalDays * 1440 + 1e-7);
            if (sampledMinute == minute) return reading;
            long wholeDays = minute / 1440;
            int year = checked((int)(wholeDays / definition.DaysPerYear + 1));
            double dayInYear = wholeDays % definition.DaysPerYear + (minute % 1440) / 1440.0;
            int index = 0;
            while (dayInYear >= definition.GetSeason(index).Days) dayInYear -= definition.GetSeason(index++).Days;
            var season = definition.GetSeason(index);
            // Each season's climate is its midpoint; interpolate through boundaries without a temperature jump.
            double local = dayInYear - season.Days * .5;
            var neighbour = definition.GetSeason((index + (local < 0 ? definition.SeasonCount - 1 : 1)) % definition.SeasonCount);
            double blend = Math.Abs(local) / ((season.Days + neighbour.Days) * .5);
            double mean = season.Temperature + (neighbour.Temperature - season.Temperature) * blend;
            double hours = season.DaylightHours + (neighbour.DaylightHours - season.DaylightHours) * blend;
            double hour = (minute % 1440) / 60.0;
            double sunrise = 12 - hours * .5;
            double sun = Math.Max(0, Math.Sin(Math.PI * Math.Clamp((hour - sunrise) / hours, 0, 1)));
            double temperature = mean + definition.DailyTemperatureSwing * Math.Cos((hour - 14) * Math.PI / 12);
            float light = (float)Math.Round(definition.NightLight + (definition.DayLight - definition.NightLight) * sun, 1);
            reading = new CalendarReading(minute, year, season, (int)dayInYear + 1, (float)sun, (float)Math.Round(temperature, 1), light, (float)hours);
            sampledMinute = minute;
            return reading;
        }
        public CalendarCheckpoint Capture()
        {
            if (definition == null) return new CalendarCheckpoint();
            var seasons = new SavedCalendarSeason[definition.SeasonCount];
            for (int i = 0; i < seasons.Length; i++)
            {
                var s = definition.GetSeason(i);
                seasons[i] = new SavedCalendarSeason { id = s.Id, name = s.Name, days = s.Days, temperature = s.Temperature, daylightHours = s.DaylightHours };
            }
            return new CalendarCheckpoint { enabled = true, elapsedSeconds = elapsed, secondsPerDay = definition.SecondsPerDay,
                startHour = definition.StartHour, dailyTemperatureSwing = definition.DailyTemperatureSwing,
                nightLight = definition.NightLight, dayLight = definition.DayLight, seasons = seasons };
        }
        public void Restore(CalendarCheckpoint saved)
        {
            if (saved == null) throw new ArgumentException("Missing calendar checkpoint.");
            CalendarDefinition next = null;
            if (!saved.enabled)
            {
                if (saved.elapsedSeconds != 0 || saved.secondsPerDay != 0 || saved.startHour != 0 || saved.dailyTemperatureSwing != 0 ||
                    saved.nightLight != 0 || saved.dayLight != 0 || (saved.seasons != null && saved.seasons.Length != 0))
                    throw new ArgumentException("Disabled calendar contains state.");
            }
            else
            {
                if (!double.IsFinite(saved.elapsedSeconds) || saved.elapsedSeconds < 0 || saved.elapsedSeconds > MaximumSeconds || saved.seasons == null)
                    throw new ArgumentException("Invalid calendar elapsed time or missing seasons.");
                var seasons = new SeasonDefinition[saved.seasons.Length];
                for (int i = 0; i < seasons.Length; i++)
                {
                    var s = saved.seasons[i] ?? throw new ArgumentException("Missing calendar season.");
                    seasons[i] = new SeasonDefinition(s.id, s.name, s.days, s.temperature, s.daylightHours);
                }
                next = new CalendarDefinition(saved.secondsPerDay, saved.startHour, saved.dailyTemperatureSwing, saved.nightLight, saved.dayLight, seasons);
                ValidateClimate(next);
                if (saved.elapsedSeconds / next.SecondsPerDay / next.DaysPerYear >= int.MaxValue - 1)
                    throw new ArgumentException("Calendar year is out of range.");
            }
            definition = next; elapsed = saved.elapsedSeconds; sampledMinute = -1; reading = default;
        }
    }
}
