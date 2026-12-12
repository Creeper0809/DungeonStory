using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.Serialization;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Characters/Monster form")]
    public sealed class MonsterFormSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private Color32 tint = new(122, 202, 165, 255);
        [SerializeField] private MonsterAdornmentSO[] adornments = Array.Empty<MonsterAdornmentSO>();
        // Older assets stored a positive scale. New assets use authored parts exclusively.
        [SerializeField, HideInInspector, FormerlySerializedAs("crestScale")] private float legacyCrestScale;
        [SerializeField, HideInInspector, FormerlySerializedAs("replaceOriginalCrest")] private bool legacyReplacedCrest;
        public string Id => WorldContentKey.Require(id, name);
        public KinAppearance Compile()
        {
            var parts = new List<KinShape>();
            if (!legacyReplacedCrest && legacyCrestScale != 0)
                MonsterAdornmentSO.Append(LegacyStrokes(legacyCrestScale), parts, tint, name);
            foreach (var adornment in adornments)
            {
                if (!adornment) throw new ArgumentException("Missing adornment on monster form " + name);
                adornment.AppendTo(parts, tint);
            }
            return new KinAppearance(Id, parts);
        }

#if UNITY_EDITOR
        public static MonsterAdornmentSO.Stroke[] CreateLegacyAdornment(float scale) => LegacyStrokes(scale);
#endif
        private static MonsterAdornmentSO.Stroke[] LegacyStrokes(float scale)
        {
            if (!(scale >= .25f && scale <= 2f)) throw new ArgumentException("Invalid legacy crest scale: " + scale);
            var root = new Vector2(.083f, .17f);
            float reach = .12f * scale;
            var tip = new Vector2(.095f + reach, .24f + reach);
            var cap = (tip - root) * .09f;
            return new[]
            {
                new MonsterAdornmentSO.Stroke { start = new Vector2(.128f, -.06f), end = new Vector2(.128f, .10f), width = .10f, mirror = true, useBodyColor = true },
                new MonsterAdornmentSO.Stroke { start = root, end = tip, width = .07f, mirror = true, useBodyColor = true },
                new MonsterAdornmentSO.Stroke { start = tip - cap, end = tip + cap, width = .036f, mirror = true, color = new Color32(249, 235, 198, 255) }
            };
        }
    }
}
