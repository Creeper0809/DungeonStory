using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Pregnancy Profile")]
    public sealed class BodyPregnancySO : ScriptableObject
    {
        [SerializeField] private string compatibilityGroup;
        [SerializeField] private CharacterSex carryingSex = CharacterSex.Female;
        [SerializeField] private double adultYears = 18, limitYears = 50, durationSeconds = 900;
        [SerializeField, Range(0, 1)] private float chancePerRest = .30f;
        [SerializeField] private float earlyWalking = 1, middleWalking = .85f, lateWalking = .65f;
        internal BodyPregnancyRule Compile() => new(compatibilityGroup, adultYears, limitYears, durationSeconds,
            chancePerRest, earlyWalking, middleWalking, lateWalking, carryingSex);
    }
}
