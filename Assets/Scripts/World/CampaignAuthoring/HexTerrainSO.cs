using DungeonStory.World.WorldMap;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Hex Terrain")]
    public sealed class HexTerrainSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField, Min(0)] private int weight = 1;
        [SerializeField, Min(.01f)] private float moveCost = 1;
        [SerializeField] private bool passable = true;
        [SerializeField] private Color tint = Color.green;

        internal string Id => WorldContentKey.Require(id, name);
        internal HexTerrain Compile()
        {
            Color32 color = tint;
            uint rgb = (uint)(color.r << 16 | color.g << 8 | color.b);
            return new HexTerrain(Id, label, weight, moveCost, passable, rgb);
        }
    }
}
