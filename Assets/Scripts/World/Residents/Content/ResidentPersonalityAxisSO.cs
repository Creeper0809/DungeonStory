using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Personality Axis")]
    public sealed class ResidentPersonalityAxisSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private string positiveLabel;
        [SerializeField] private string negativeLabel;

        public string Id => WorldContentKey.Require(id, name);
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? Id : displayName;
        public string PositiveLabel => positiveLabel ?? string.Empty;
        public string NegativeLabel => negativeLabel ?? string.Empty;
    }
}
