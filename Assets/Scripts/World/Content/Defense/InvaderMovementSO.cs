using DungeonStory.World.Navigation;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Defense/Invader Movement")]
    public sealed class InvaderMovementSO : ScriptableObject
    {
        [SerializeField, Min(.01f)] private double cellsPerSecond = 1;
        [SerializeField] private TraversalKind allowedKinds = TraversalKind.Walk | TraversalKind.Stairs;
        [SerializeField] private bool canSwim;
        [SerializeField] private bool canOpenDoors;
        [SerializeField, Min(1)] private int standingHeightCells = 2;
        internal double CellsPerSecond => cellsPerSecond;
        internal TraversalPolicy CreatePolicy() => new TraversalPolicy(canOpenDoors: canOpenDoors, canSwim: canSwim, allowedKinds: allowedKinds, standingHeightCells: standingHeightCells);
    }
}
