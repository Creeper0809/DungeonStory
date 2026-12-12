using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Presentation/Weapon effects")]
    public sealed class WeaponEffectsSO : ScriptableObject
    {
        [Serializable] private struct Style
        {
            [SerializeField] private Color core, trail, impact;
            [SerializeField, Min(.001f)] private float width, length, trailLength;
            [SerializeField, Min(0)] private float flashSeconds, impactSeconds;
            internal WeaponShotStyle Compile() => new(core, trail, impact, width, length, trailLength, flashSeconds, impactSeconds);
            internal static Style Bullet => new() { core = new Color(1,.98f,.74f), trail = new Color(1,.57f,.12f,.75f), impact = new Color(1,.86f,.35f), width = .045f, length = .19f, trailLength = .8f, flashSeconds = .045f, impactSeconds = .09f };
        }
        [Serializable] private struct Override
        {
            [SerializeField] private EquipmentDefinitionSO[] weapons;
            [SerializeField] private Style style;
            internal void Append(Dictionary<string, WeaponShotStyle> result)
            {
                if (weapons == null || weapons.Length == 0) throw new ArgumentException("Weapon effect group has no equipment.");
                var compiled = style.Compile();
                foreach (var weapon in weapons) if (!weapon || !result.TryAdd(weapon.Id, compiled)) throw new ArgumentException("Missing or duplicate weapon effect equipment.");
            }
        }
        [SerializeField] private Style defaultStyle = Style.Bullet;
        [SerializeField] private Override[] overrides = Array.Empty<Override>();
        internal Dictionary<string, WeaponShotStyle> Compile(out WeaponShotStyle fallback)
        {
            fallback = defaultStyle.Compile();
            if (overrides == null) throw new ArgumentException("Missing weapon effect groups on " + name);
            var result = new Dictionary<string, WeaponShotStyle>(StringComparer.Ordinal);
            foreach (var row in overrides) row.Append(result);
            return result;
        }
    }
    internal readonly struct WeaponShotStyle
    {
        internal readonly Color32 Core, Trail, Impact;
        internal readonly float Width, Length, TrailLength, FlashSeconds, ImpactSeconds;
        internal WeaponShotStyle(Color core, Color trail, Color impact, float width, float length, float trailLength, float flash, float impactSeconds)
        {
            static bool Positive(float v) => float.IsFinite(v) && v > 0;
            if (!Positive(width) || !Positive(length) || !Positive(trailLength) || !float.IsFinite(flash) || flash < 0 || !Positive(impactSeconds)) throw new ArgumentException("Invalid weapon effect dimensions or lifetime.");
            Core = core; Trail = trail; Impact = impact; Width = width; Length = length; TrailLength = trailLength; FlashSeconds = flash; ImpactSeconds = impactSeconds;
        }
    }
}
