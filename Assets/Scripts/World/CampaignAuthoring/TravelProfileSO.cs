using DungeonStory.World.Travel;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Travel Profile")]
    public sealed class TravelProfileSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(.01f)] private float speed = 1;
        [SerializeField] private bool canAssist = true;
        [SerializeField, Min(0)] private float escortBurden = .25f;

        internal string Id => WorldContentKey.Require(id, name);
        internal TravelProfile Compile() => new TravelProfile(Id, speed, canAssist, escortBurden);
    }
}
