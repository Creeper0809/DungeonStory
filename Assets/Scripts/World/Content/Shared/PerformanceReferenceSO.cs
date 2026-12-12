using UnityEngine;

namespace DungeonStory.World.Content
{
    // A typed reference that action definitions in separate assemblies can serialize.
    public abstract class PerformanceReferenceSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        public string Id => WorldContentKey.Require(id, name);
    }
}
