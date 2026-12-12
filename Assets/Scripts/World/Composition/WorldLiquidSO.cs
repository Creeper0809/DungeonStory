using System;
using DungeonStory.World.Liquids;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Liquid Material")]
    public sealed class WorldLiquidSO : ScriptableObject
    {
        [SerializeField] private WorldItemSO fluid;
        [SerializeField, Min(.000001f)] private double density = 1;
        public WorldItemSO Fluid => fluid;

        internal LiquidMaterialDefinition Compile(Converter<WorldItemSO, string> resolve)
        {
            if (!fluid || resolve == null || !double.IsFinite(density) || density <= 0)
                throw new ArgumentException("Liquid material requires a registered fluid and positive finite density: " + name);
            string id = resolve(fluid);
            if (string.IsNullOrWhiteSpace(id) || id != fluid.Id)
                throw new ArgumentException("Liquid material resolver returned a different fluid identity: " + name);
            return new LiquidMaterialDefinition(id, density);
        }
    }
}
