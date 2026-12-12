using System;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Stairway")]
    public sealed class StairwaySO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField, Min(1)] private int openingWidth = 3;
        [SerializeField, Min(1)] private int cost = 800;
        [SerializeField] private bool bidirectional = true;
        public string Id => WorldContentKey.Require(id, name);
        public string DisplayName => string.IsNullOrWhiteSpace(displayName)
            ? throw new ArgumentException("Missing stairway display name on " + name) : displayName;
        public TraversalLink CreateLink(string instanceId, CellCoord from, CellCoord to)
        {
            _ = Id; _ = DisplayName;
            return new TraversalLink(instanceId, from, to, TraversalKind.Stairs, cost, bidirectional, openingWidth: openingWidth);
        }
    }
}
