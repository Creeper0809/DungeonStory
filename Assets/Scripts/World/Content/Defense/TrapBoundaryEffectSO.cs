using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Defense/Trap Effects/Boundary actuator")]
    public sealed class TrapBoundaryEffectSO : TrapEffectSO
    {
        [SerializeField] private BoundaryAxis axis = BoundaryAxis.Horizontal;
        [SerializeField] private int offsetX, offsetY;
        [SerializeField] private bool open = true;
        [Tooltip("Restore the opposite boundary state before the fixed mechanism can rearm.")]
        [SerializeField] private bool restoreOnRearm;
        [SerializeField, Min(0)] private double outputCost = 1;
        public override TrapEffectDefinition Compile() => TrapEffectDefinition.Boundary(axis, offsetX, offsetY, open, outputCost, restoreOnRearm);
    }
}
