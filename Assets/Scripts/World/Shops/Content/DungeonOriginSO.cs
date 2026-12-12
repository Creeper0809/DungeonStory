using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Visiting Dungeon")]
    public sealed class DungeonOriginSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        public string Id => WorldContentKey.Require(id, name);
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
    }
}
