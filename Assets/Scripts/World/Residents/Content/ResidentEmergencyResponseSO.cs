using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    public abstract class ResidentEmergencyResponseSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        internal ResidentActivity Compile() => new ResidentActivity(WorldContentKey.Require(id, name),
            CreateExecutor(), 0, System.Array.Empty<ResidentConsideration>());
        internal abstract ResidentExecutor CreateExecutor();
    }
}
