using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Fluid Origin")]
    public sealed class FluidOriginSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        public string Id => WorldContentKey.Require(id, name);
    }
}
