using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [Serializable]
    public struct ItemAmount
    {
        [SerializeField] private WorldItemSO item;
        [SerializeField, Min(1)] private int units;
        public Construction.ConstructionMaterial Compile(Converter<WorldItemSO, string> itemId)
            => new Construction.ConstructionMaterial(itemId(item), units);

        public static Construction.ConstructionMaterial[] CompileAll(ItemAmount[] source, Converter<WorldItemSO, string> itemId)
        {
            if (source == null) throw new ArgumentException("Missing material list.");
            var result = new Construction.ConstructionMaterial[source.Length];
            for (int i = 0; i < result.Length; i++) result[i] = source[i].Compile(itemId);
            return result;
        }
    }
}
