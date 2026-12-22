using System;
using System.Collections.Generic;

namespace DungeonStory.World.Runes
{
    public sealed class RunePreviewDummy
    {
        public IReadOnlyList<string> Keywords { get; }
        public double BaseDamage { get; }

        public RunePreviewDummy(IEnumerable<string> keywords = null, double baseDamage = 1)
        {
            Keywords = RuneRules.Strings(keywords);
            BaseDamage = RuneRules.Number(baseDamage);
        }
    }

    public sealed class RunePreviewStepTrace
    {
        internal RunePreviewStepTrace() { }
        public int StepOrder { get; internal set; }
        public int SlotIndex { get; internal set; }
        public string RuneId { get; internal set; }
        public IReadOnlyList<string> AppliedKeywords { get; internal set; }
        public double EstimatedDamage { get; internal set; }
        public double EstimatedStun { get; internal set; }
        public IReadOnlyList<string> TriggeredReactions { get; internal set; }
        public string Notes { get; internal set; }
    }

    public sealed class RunePreviewSimulationResult
    {
        internal RunePreviewSimulationResult() { }
        public IReadOnlyList<RunePreviewStepTrace> Steps { get; internal set; }
        public string EstimatedOverloadBacklashSummary { get; internal set; }
        public long TotalMaterialUnits { get; internal set; }
        public double InstabilityPercent { get; internal set; }
    }

    public static class RunePreviewSimulator
    {
        internal static void Predict(CompiledCircuit circuit, RuneCatalog catalog)
        {
            var positive = new List<string>();
            var negative = new List<string>();
            Walk(circuit, catalog, null, positive, negative, null);
            circuit.PredictedSynergies = positive.AsReadOnly();
            circuit.PredictedAntiSynergies = negative.AsReadOnly();
        }

        public static RunePreviewSimulationResult Simulate(CompiledCircuit circuit, RuneCatalog catalog,
            RunePreviewDummy dummy = null)
        {
            if (circuit == null || catalog == null) throw new ArgumentNullException();
            if (circuit.ValidationError != null) throw new InvalidOperationException(circuit.ValidationError);
            var traces = new List<RunePreviewStepTrace>();
            Walk(circuit, catalog, dummy ?? new RunePreviewDummy(), new List<string>(), new List<string>(), traces);
            long total = 0;
            foreach (var item in circuit.MaterialRequirements) total += item.Units;
            var active = new List<string>(circuit.PredictedKeywords);
            active.AddRange(circuit.EnvironmentalTags);
            return new RunePreviewSimulationResult {
                Steps = traces.AsReadOnly(), TotalMaterialUnits = total,
                InstabilityPercent = 100 * circuit.TotalInstabilityChance,
                EstimatedOverloadBacklashSummary = circuit.TotalInstabilityChance == 0 ? "안전" :
                    active.Count == 0 ? "발동 위치에 역류" : "역류 가능 효과 " + string.Join(", ", active)
            };
        }

        private static void Walk(CompiledCircuit circuit, RuneCatalog catalog, RunePreviewDummy dummy,
            List<string> positive, List<string> negative, List<RunePreviewStepTrace> traces)
        {
            var state = dummy == null ? new HashSet<string>() : new HashSet<string>(dummy.Keywords);
            var order = new List<CompiledExecutionStep>();
            foreach (var step in circuit.Steps)
            {
                int i = order.Count;
                while (i > 0 && order[i - 1].DelaySeconds > step.DelaySeconds) i--;
                order.Insert(i, step);
            }
            foreach (var step in order)
            {
                var reactions = new List<string>();
                if (step.Effect == RunePostTriggerEffect.AbsorbConvert) state.Clear();
                for (int n = 0; n < step.SplitCount; n++)
                {
                    foreach (string tag in step.EnvironmentalTags) Apply(tag);
                    foreach (string key in step.AppliedKeywords) Apply(key);
                }
                if (traces == null) continue;
                int bounceHits = 1 + step.BounceCount;
                double power = step.Rune.Category == RuneCategory.Action ?
                    dummy.BaseDamage * step.PowerMultiplier * step.SplitCount * bounceHits : 0;
                string extra = (step.ChainTargets > 0 ? $", 연쇄 +{step.ChainTargets}" : "") +
                    (step.BounceCount > 0 ? $", 튕김 {step.BounceCount}회" : "") +
                    (step.BurstTotal > 1 ? $", 연발 {step.BurstIndex + 1}/{step.BurstTotal}" : "");
                traces.Add(new RunePreviewStepTrace {
                    SlotIndex = step.SlotIndex, RuneId = step.RuneId, StepOrder = traces.Count + 1,
                    AppliedKeywords = step.AppliedKeywords, TriggeredReactions = reactions.AsReadOnly(),
                    EstimatedDamage = step.NonLethalStun ? 0 : power, EstimatedStun = step.NonLethalStun ? power : 0,
                    Notes = $"{step.Rune.DisplayName} ×{step.SplitCount}{extra}, 지연 {circuit.TriggerDelaySeconds + step.DelaySeconds:0.##}초"
                });

                void Apply(string key)
                {
                    foreach (var hint in catalog.ReactionHints)
                    {
                        if (hint.Incoming != key || !state.Contains(hint.Previous)) continue;
                        var labels = hint.IsAntiSynergy ? negative : positive;
                        if (!labels.Contains(hint.Label)) labels.Add(hint.Label);
                        if (!reactions.Contains(hint.Label)) reactions.Add(hint.Label);
                    }
                    state.Add(key);
                }
            }
        }
    }
}
