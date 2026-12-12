using System;
using DungeonStory.World.Calendar;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Calendar")]
    public sealed class WorldCalendarSO : ScriptableObject
    {
        [Serializable] private sealed class Season
        {
            [SerializeField] private string id, displayName;
            [SerializeField, Min(1)] private int days = 10;
            [SerializeField] private float temperature;
            [SerializeField, Range(2,22)] private float daylightHours = 12;
            internal Season(string id, string name, float temperature, float hours)
            { this.id = id; displayName = name; this.temperature = temperature; daylightHours = hours; }
            internal SeasonDefinition Compile() => new(id, displayName, days, temperature, daylightHours);
        }
        [SerializeField, Min(1)] private float secondsPerDay = 600;
        [SerializeField, Range(0,23.99f)] private float startHour = 8;
        [SerializeField, Range(0,30)] private float dailyTemperatureSwing = 4;
        [SerializeField, Range(0,100)] private float nightLight = 5, dayLight = 70;
        [SerializeField] private Season[] seasons = { new("spring", "봄", 16, 12), new("summer", "여름", 28, 15),
            new("autumn", "가을", 12, 12), new("winter", "겨울", -5, 9) };
        internal CalendarDefinition Compile() => new(secondsPerDay, startHour, dailyTemperatureSwing, nightLight, dayLight,
            Array.ConvertAll(seasons ?? throw new ArgumentException("Missing calendar seasons."), s => s?.Compile() ?? throw new ArgumentException("Missing calendar season.")));
    }
}
