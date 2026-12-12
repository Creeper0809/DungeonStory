using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Health/Biology")]
    public sealed class BodyBiologySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        public string Id => WorldContentKey.Require(id, name);
        internal string Compile()
        {
            if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("Missing biology label on " + name);
            return Id;
        }
    }
}
