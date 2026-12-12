using DungeonStory.World.Encounters;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Encounters/Distance Visibility")]
    public sealed class DistanceEncounterVisibilitySO : EncounterVisibilitySO
    {
        [SerializeField, Min(0)] private int radius;
        internal override EncounterVisibility Compile() => new DistanceEncounterVisibility(radius);
    }
}
