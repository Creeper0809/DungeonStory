using System;
using DungeonStory.World.Content;
using UnityEngine;
namespace DungeonStory.World.ResourceSites
{
    [CreateAssetMenu(menuName="DungeonStory/World/Resource Site")]
    public sealed class ResourceSiteDefinitionSO:ScriptableObject
    {
        [SerializeField,WorldContentIdentity] private string id;
        [SerializeField] private WorldItemSO resource;
        [SerializeField,Min(.001f)] private float unitsPerSecond=1;
        [SerializeField] private bool emitsLiquid;
        [SerializeField] private bool pumpOnlyLiquid;
        [SerializeField,Range(.001f,1)] private float maximumDepth=1;
        [SerializeField,Min(0)] private float cycleSeconds,activeSeconds;
        public string Id=>WorldContentKey.Require(id,name);
        public string ResourceKind=>resource ? resource.Id : throw new ArgumentException("Missing resource on "+name);
        public ResourceSiteDefinition Compile(Converter<WorldItemSO, string> resolveItem = null)=>new ResourceSiteDefinition(Id,
            resolveItem != null ? resolveItem(resource) : ResourceKind,unitsPerSecond,emitsLiquid,maximumDepth,cycleSeconds,activeSeconds,pumpOnlyLiquid);
    }
}
