using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Task")]
    public sealed class ResidentTaskSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        public string Id => WorldContentKey.Require(id, name);
        internal string Label => !string.IsNullOrWhiteSpace(label) ? label :
            throw new ArgumentException($"Missing task label on {name}.");
    }
}
