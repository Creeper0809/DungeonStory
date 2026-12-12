using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Work Proficiency")]
    public sealed class WorkProficiencySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        public string Id => WorldContentKey.Require(id, name);
    }
}
