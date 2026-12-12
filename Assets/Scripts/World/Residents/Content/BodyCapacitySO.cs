using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Body Capacity")]
    public sealed class BodyCapacitySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        public string Id => WorldContentKey.Require(id, name);
    }
}
