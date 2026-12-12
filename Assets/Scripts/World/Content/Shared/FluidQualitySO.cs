using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Fluid Quality")]
    public sealed class FluidQualitySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        public string Id => WorldContentKey.Require(id, name);
    }
}
