using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Appearance/Character Digestion Style")]
    public sealed class CharacterDigestionStyleSO : ScriptableObject
    {
        [Serializable] private sealed class Food
        {
            [SerializeField] internal WorldItemSO item;
            [SerializeField] internal FoodDigestionVisualSO visual;
        }
        [SerializeField, Tooltip("Centre XY and half-size ZW in source pixels, bottom-left origin.")]
        private Vector4 region = new(54,70,6,5);
        [SerializeField, Tooltip("Unlisted foods intentionally produce no visible contents.")]
        private Food[] foods = Array.Empty<Food>();

        internal sealed class Definition
        {
            internal Vector4 Region { get; }
            private readonly Dictionary<string,FoodDigestionVisualSO.Definition> foods = new(StringComparer.Ordinal);
            internal Definition(CharacterDigestionStyleSO source)
            {
                Region=source.region;
                if(!float.IsFinite(Region.x)||!float.IsFinite(Region.y)||!float.IsFinite(Region.z)||!float.IsFinite(Region.w)||
                    Region.z<=0||Region.w<=0||Region.x-Region.z<0||Region.y-Region.w<0||Region.x+Region.z>128||Region.y+Region.w>128)
                    throw new ArgumentException("Invalid digestion region: "+source.name);
                foreach(var row in source.foods??throw new ArgumentException("Missing foods: "+source.name))
                {
                    if(row==null||!row.item||!row.visual||!foods.TryAdd(row.item.Id,row.visual.Compile()))
                        throw new ArgumentException("Missing or duplicate digestion food: "+source.name);
                }
            }
            internal bool TryFood(string item,out FoodDigestionVisualSO.Definition visual) => foods.TryGetValue(item,out visual);
        }
        internal Definition Compile() => new(this);
    }
}
