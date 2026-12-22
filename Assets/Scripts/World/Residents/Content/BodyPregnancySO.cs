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
        [SerializeField, Min(0), Tooltip("임신 기간 동안 자궁 손상 비율에 비례해 줄어드는 태아 건강입니다.")]
        private double fetalLossPerTerm = 1.5;
        [SerializeField] private float earlyWalking = 1, middleWalking = .85f, lateWalking = .65f;
        internal BodyPregnancyRule Compile() => new(compatibilityGroup, adultYears, limitYears, durationSeconds,
            chancePerRest, earlyWalking, middleWalking, lateWalking, carryingSex, fetalLossPerTerm);
    }
}
