using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Trait")]
    public sealed class ResidentTraitSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label;
        [SerializeField, TextArea] private string description;
        [SerializeField] private ResidentTraitEffectSO[] effects = Array.Empty<ResidentTraitEffectSO>();
        [SerializeField] private EffectGroup[] conditionalEffects = Array.Empty<EffectGroup>();

        public string Id => WorldContentKey.Require(id, name);
        internal string DisplayLabel => string.IsNullOrWhiteSpace(label) ? Id : label;

        [Serializable] private sealed class EffectGroup
        {
            public ResidentTraitConditionSO condition;
            public ResidentTraitEffectSO[] effects = Array.Empty<ResidentTraitEffectSO>();
        }

        internal ResidentTraitDefinition Compile(in ResidentTraitCompileContext context)
        {
            string key = Id;
            var lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(description)) lines.Add(description);
            double totalPower = 0;
            var compiled = new List<ResidentTraitEffect>(CompileEffects(effects, in context, key, 1d, ref totalPower));
            List<string> axes = null;
            foreach (var effect in effects)
            {
                if (effect is not ResidentPersonalityBiasTraitSO bias) continue;
                axes ??= new List<string>();
                if (!axes.Contains(bias.AxisId)) axes.Add(bias.AxisId);
            }
            // Keep the full description for other consumers. The inspector already shows
            // the resulting personality strength, so the tooltip needs only the extra effects.
            List<string> extras = null;
            if (axes != null)
            {
                extras = new List<string>(lines);
                foreach (var effect in effects)
                    if (effect is not ResidentPersonalityBiasTraitSO) extras.Add(effect.Describe());
            }
            if (effects.Length > 0) lines.Add(Describe(effects));
            foreach (var group in conditionalEffects ?? Array.Empty<EffectGroup>())
            {
                if (group == null || !group.condition || group.effects == null || group.effects.Length == 0)
                    throw new ArgumentException($"Conditional effects on trait '{key}' need a condition and at least one effect.");
                group.condition.ValidatePower(key);
                var groupEffects = CompileEffects(group.effects, in context, key, group.condition.PowerScale, ref totalPower);
                if (group.condition.IsLive)
                {
                    for (int i = 0; i < groupEffects.Length; i++)
                    {
                        if (!groupEffects[i].SupportsLiveCondition)
                            throw new ArgumentException($"Effect '{group.effects[i].name}' on trait '{key}' cannot be combined with live condition '{group.condition.name}'.");
                    }
                    compiled.Add(new LiveConditionalEffects(group.condition.CompileLive(in context), groupEffects));
                }
                else
                {
                    compiled.Add(new StaticConditionalEffects(group.condition.Compile(in context), groupEffects));
                }
                string conditional = group.condition.Describe() + " · " + Describe(group.effects);
                lines.Add(conditional);
                extras?.Add(conditional);
            }
            return new ResidentTraitDefinition(key, label, string.Join("\n", lines), compiled.ToArray(), totalPower,
                axes, extras == null ? null : string.Join("\n", extras));
        }

        private static string Describe(ResidentTraitEffectSO[] effects) =>
            string.Join(", ", Array.ConvertAll(effects, effect => effect.Describe()));

        private static ResidentTraitEffect[] CompileEffects(ResidentTraitEffectSO[] effects, in ResidentTraitCompileContext context, string key,
            double powerScale, ref double totalPower)
        {
            if (effects == null) throw new ArgumentException($"Missing effect list on trait '{key}'.");
            var compiled = new ResidentTraitEffect[effects.Length];
            var seen = new HashSet<ResidentTraitEffectSO>();
            for (int i = 0; i < effects.Length; i++)
            {
                var effect = effects[i];
                if (!effect || !seen.Add(effect)) throw new ArgumentException($"Missing or repeated effect on trait '{key}' at {i}.");
                effect.ValidatePower(key);
                totalPower += effect.PowerValue * powerScale;
                compiled[i] = effect.Compile(in context);
            }
            return compiled;
        }

        private sealed class StaticConditionalEffects : ResidentTraitEffect
        {
            private readonly Predicate<ResidentTraitModifiers> matches;
            private readonly ResidentTraitEffect[] effects;
            internal StaticConditionalEffects(Predicate<ResidentTraitModifiers> matches, ResidentTraitEffect[] effects)
            { this.matches = matches; this.effects = effects; }

            internal override bool SupportsLiveCondition => false;
            internal override void Apply(ResidentTraitModifiers modifiers)
            {
                if (!matches(modifiers)) return;
                foreach (var effect in effects) effect.Apply(modifiers);
            }
        }

        private sealed class LiveConditionalEffects : ResidentTraitEffect
        {
            private readonly ResidentTraitLiveCondition matches;
            private readonly ResidentTraitEffect[] effects;
            internal LiveConditionalEffects(ResidentTraitLiveCondition matches, ResidentTraitEffect[] effects)
            { this.matches = matches; this.effects = effects; }

            internal override bool SupportsLiveCondition => false;
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.AddLiveGroup(matches, effects);
        }
    }
}
