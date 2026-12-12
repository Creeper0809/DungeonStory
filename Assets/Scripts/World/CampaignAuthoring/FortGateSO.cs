using DungeonStory.World.Expeditions;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Fortress Gate")]
    public sealed class FortGateSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private Vector2Int outside, inside, lever;
        internal string Id => WorldContentKey.Require(id, name);
        internal FortGate Compile() => new FortGate(Id, Cell(outside), Cell(inside), Cell(lever));
        private static CellCoord Cell(Vector2Int value) => new CellCoord(value.x, value.y);
    }
}
