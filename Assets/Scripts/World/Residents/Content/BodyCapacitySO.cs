using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Capacity")]
    public sealed class BodyCapacitySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        internal string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public string Id => WorldContentKey.Require(id, name);
    }
}
