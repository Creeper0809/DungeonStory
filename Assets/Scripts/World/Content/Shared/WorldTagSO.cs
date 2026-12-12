using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Item Tag")]
    public sealed class WorldTagSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        public string Key => !string.IsNullOrWhiteSpace(id) && id.Length > 1 && id[0] == '#' && id.Trim() == id
            ? id : throw new ArgumentException($"Invalid item tag on {name}.");
    }
}
