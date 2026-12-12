using DungeonStory.World.Campaign;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/First Raid")]
    public sealed class FirstRaidSO : ScriptableObject
    {
        [SerializeField, Min(0)] private double minimumPeaceSeconds = 1200;
        [SerializeField, Min(0), Tooltip("Zero disables the maximum peace deadline; the first raid waits for settlement readiness.")] private double maximumPeaceSeconds = 0;
        [SerializeField, Min(0)] private double readinessHoldSeconds = 60;
        [SerializeField, Min(.01f)] private double recheckSeconds = 5;
        [SerializeField, Min(1)] private int firstWave = 1;
        [SerializeField, Min(0)] private double warningSeconds = 180;
        [SerializeField, Min(0)] private double recoverySeconds = 600;
        [SerializeField, Min(0)] private double shelteredBedsPerResident = 1;
        [SerializeField, Min(0)] private double foodMealsPerResident = 1;
        [SerializeField, Min(0)] private int armedResidents = 1;

        internal FirstRaidDefinition Compile() => new(minimumPeaceSeconds, maximumPeaceSeconds,
            readinessHoldSeconds, recheckSeconds, firstWave, warningSeconds, recoverySeconds,
            shelteredBedsPerResident, foodMealsPerResident, armedResidents);
    }
}
