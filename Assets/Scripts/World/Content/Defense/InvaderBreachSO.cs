using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Boundary Breach")]
    public sealed class InvaderBreachSO : ScriptableObject
    {
        [SerializeField] private bool canBreakDoors=true;
        [SerializeField] private bool canBreakWalls=true;
        [SerializeField,Min(.01f)] private double damagePerStrike=10;
        [SerializeField,Min(.01f)] private double strikeSeconds=1;
        internal BoundaryBreachDefinition CreateDefinition()=>new(canBreakDoors,canBreakWalls,damagePerStrike,strikeSeconds);
    }
}
