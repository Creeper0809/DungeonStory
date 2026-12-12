using DungeonStory.World.Industry;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Hostile capture")]
    public sealed class HostileCaptureSO:ScriptableObject
    {
        [SerializeField,Min(.1f)] private double searchRadiusCells=12;
        [SerializeField,Min(.1f)] private double maximumCarryMassKilograms=120;
        public HostileCaptureDefinition Compile()=>new(searchRadiusCells,maximumCarryMassKilograms);
    }
}
