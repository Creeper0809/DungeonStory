using System;
using System.Collections.Generic;
using System.Text;

namespace DungeonStory.World.Residents
{
    public static class AcquiredHistoryAxes
    {
        public const int Count = 24;
        public const string RaidMelee = "h_raid_melee";
        public const string HuntRanged = "h_hunt_ranged";
        public const string ArcaneMagic = "h_arcane_magic";
        public const string GuardWarden = "h_guard_warden";
        public const string AnimalCare = "h_animal_care";
        public const string Expedition = "h_expedition";
        public const string PlunderSeen = "h_plunder_seen";
        public const string ConstructHaul = "h_construct_haul";
        public const string CraftRepair = "h_craft_repair";
        public const string Research = "h_research";
        public const string PlumbingEng = "h_plumbing_eng";
        public const string Cooking = "h_cooking";
        public const string HarvestFarm = "h_harvest_farm";
        public const string MedicalCare = "h_medical_care";
        public const string InjuryHealed = "h_injury_healed";
        public const string CleanHygiene = "h_clean_hygiene";
        public const string FilthCompost = "h_filth_compost";
        public const string ColdWet = "h_cold_wet";
        public const string HeatFurnace = "h_heat_furnace";
        public const string DistressEndured = "h_distress_endured";
        public const string NightWork = "h_night_work";
        public const string ShopTrade = "h_shop_trade";
        public const string SocialBond = "h_social_bond";
        public const string PerformArt = "h_perform_art";

        public static readonly string[] All =
        {
            RaidMelee, HuntRanged, ArcaneMagic, GuardWarden, AnimalCare, Expedition,
            PlunderSeen, ConstructHaul, CraftRepair, Research, PlumbingEng, Cooking,
            HarvestFarm, MedicalCare, InjuryHealed, CleanHygiene, FilthCompost, ColdWet,
            HeatFurnace, DistressEndured, NightWork, ShopTrade, SocialBond, PerformArt
        };

        private static readonly Dictionary<string, int> IndexById = BuildIndex();

        private static Dictionary<string, int> BuildIndex()
        {
            var map = new Dictionary<string, int>(All.Length, StringComparer.Ordinal);
            for (int i = 0; i < All.Length; i++) map[All[i]] = i;
            return map;
        }

        public static int IndexOf(string axisId) =>
            axisId != null && IndexById.TryGetValue(axisId, out int idx) ? idx : -1;
    }

    public readonly struct AcquiredTraitView
    {
        public string Id { get; }
        public string Title { get; }
        public string AwakeningLine { get; }
        public IReadOnlyList<string> PartIds { get; }
        public IReadOnlyList<string> PartLabels { get; }
        public IReadOnlyList<float> PersonalityDeltas { get; }
        public int MilestoneIndex { get; }

        internal AcquiredTraitView(
            string id,
            string title,
            string awakeningLine,
            string[] partIds,
            string[] partLabels,
            float[] personalityDeltas,
            int milestoneIndex)
        {
            Id = id;
            Title = title;
            AwakeningLine = awakeningLine;
            PartIds = partIds;
            PartLabels = partLabels;
            PersonalityDeltas = personalityDeltas;
            MilestoneIndex = milestoneIndex;
        }
    }

    [Serializable]
    public sealed class SavedAcquiredTrait
    {
        public string id;
        public string title;
        public string awakeningLine;
        public string[] partIds;
        public float[] personalityDeltas;
        public int milestoneIndex;
    }

    internal sealed class ResidentAcquiredTraits
    {
        internal const string TraitIdPrefix = "acquired:";
        internal static readonly double[] Milestones = { 3.0, 8.0, 20.0 };

        private sealed class Record
        {
            internal string Id;
            internal string Title;
            internal string AwakeningLine;
            internal string[] PartIds;
            internal string[] PartLabels;
            internal float[] PersonalityDeltas;
            internal int MilestoneIndex;
            internal ResidentTraitDefinition Compiled;
        }

        private readonly double[] rawHistory = new double[AcquiredHistoryAxes.Count];
        private readonly List<Record> records = new();
        private IReadOnlyList<AcquiredTraitView> cachedView = Array.Empty<AcquiredTraitView>();
        private int milestonesOpened;

        internal int MilestonesOpened => milestonesOpened;
        internal int Count => records.Count;
        internal IReadOnlyList<AcquiredTraitView> Views => cachedView;

        internal bool HasState
        {
            get
            {
                if (milestonesOpened > 0 || records.Count > 0) return true;
                for (int i = 0; i < rawHistory.Length; i++)
                    if (rawHistory[i] > 0) return true;
                return false;
            }
        }

        internal double TotalExperience
        {
            get
            {
                double sum = 0;
                for (int i = 0; i < rawHistory.Length; i++) sum += rawHistory[i];
                return sum;
            }
        }

        internal double ReadRaw(int axisIndex) =>
            axisIndex >= 0 && axisIndex < rawHistory.Length ? rawHistory[axisIndex] : 0;

        internal float ReadNormalized(int axisIndex)
        {
            double raw = ReadRaw(axisIndex);
            return raw <= 0 ? 0f : (float)(1.0 - Math.Exp(-raw / 4.0));
        }

        internal bool RecordExperience(int axisIndex, double amount)
        {
            if (axisIndex < 0 || axisIndex >= rawHistory.Length) return false;
            if (!double.IsFinite(amount) || amount <= 0) return false;
            rawHistory[axisIndex] += amount;
            return true;
        }

        internal int NextMilestoneReady()
        {
            if (milestonesOpened >= Milestones.Length) return -1;
            return TotalExperience >= Milestones[milestonesOpened] ? milestonesOpened : -1;
        }

        internal void CollectOwnedSets(out HashSet<string> partIds, out HashSet<string> titles, out HashSet<string> lines)
        {
            partIds = new HashSet<string>(StringComparer.Ordinal);
            titles = new HashSet<string>(StringComparer.Ordinal);
            lines = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                titles.Add(r.Title);
                lines.Add(r.AwakeningLine);
                for (int p = 0; p < r.PartIds.Length; p++) partIds.Add(r.PartIds[p]);
            }
        }

        internal bool TryAddAwakened(
            AcquiredTraitInferenceResult result,
            int milestoneIndex,
            ResidentRoutine routine,
            AcquiredTraitDualEncoder model,
            ResidentTraits traits,
            CharacterAllegiance side,
            out AcquiredTraitView view)
        {
            view = default;
            if (result == null || model == null || traits == null || result.SelectedPartIds.Count == 0) return false;
            int slot = Math.Max(milestoneIndex + 1, milestonesOpened + 1);
            string id = TraitIdPrefix + slot;
            for (int i = 0; i < records.Count; i++)
                if (records[i].Id == id) id = TraitIdPrefix + (records.Count + slot + 1);

            var partIds = new string[result.SelectedPartIds.Count];
            var partLabels = new string[result.SelectedPartLabels.Count];
            for (int i = 0; i < partIds.Length; i++) partIds[i] = result.SelectedPartIds[i];
            for (int i = 0; i < partLabels.Length; i++) partLabels[i] = result.SelectedPartLabels[i];
            var deltas = (float[])result.PersonalityDeltas.Clone();

            var compiled = CompileDefinition(id, result.Title, result.AwakeningLine, partIds, deltas, routine, model, out var resolvedLabels);
            if (compiled == null) return false;
            if (!traits.Change(compiled, true, side)) return false;

            var record = new Record
            {
                Id = id,
                Title = result.Title,
                AwakeningLine = result.AwakeningLine,
                PartIds = partIds,
                PartLabels = resolvedLabels,
                PersonalityDeltas = deltas,
                MilestoneIndex = milestoneIndex,
                Compiled = compiled
            };
            records.Add(record);
            if (milestoneIndex + 1 > milestonesOpened) milestonesOpened = milestoneIndex + 1;
            RebuildViews();
            view = cachedView[cachedView.Count - 1];
            return true;
        }

        internal bool TryErase(string traitId, ResidentTraits traits, CharacterAllegiance side, out string erasedLabel)
        {
            erasedLabel = null;
            if (string.IsNullOrWhiteSpace(traitId) || traits == null) return false;
            for (int i = 0; i < records.Count; i++)
            {
                if (!string.Equals(records[i].Id, traitId, StringComparison.Ordinal)) continue;
                var rec = records[i];
                if (!traits.Change(rec.Compiled, false, side)) return false;
                erasedLabel = rec.Title;
                records.RemoveAt(i);
                RebuildViews();
                return true;
            }
            return false;
        }

        internal void Capture(SavedCharacterMemory target)
        {
            if (!HasState)
            {
                target.acquiredHistory = null;
                target.acquiredMilestonesOpened = 0;
                target.acquiredTraits = null;
                return;
            }
            target.acquiredHistory = (double[])rawHistory.Clone();
            target.acquiredMilestonesOpened = milestonesOpened;
            if (records.Count == 0)
            {
                target.acquiredTraits = null;
                return;
            }
            target.acquiredTraits = new SavedAcquiredTrait[records.Count];
            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                target.acquiredTraits[i] = new SavedAcquiredTrait
                {
                    id = r.Id,
                    title = r.Title,
                    awakeningLine = r.AwakeningLine,
                    partIds = (string[])r.PartIds.Clone(),
                    personalityDeltas = (float[])r.PersonalityDeltas.Clone(),
                    milestoneIndex = r.MilestoneIndex
                };
            }
        }

        internal void Restore(
            SavedCharacterMemory saved,
            ResidentRoutine routine,
            AcquiredTraitDualEncoder model,
            ResidentTraits traits,
            CharacterAllegiance side)
        {
            Array.Clear(rawHistory, 0, rawHistory.Length);
            records.Clear();
            milestonesOpened = 0;
            cachedView = Array.Empty<AcquiredTraitView>();

            if (saved == null) return;
            if (saved.acquiredMilestonesOpened < 0 || saved.acquiredMilestonesOpened > Milestones.Length)
                throw new ArgumentException("Invalid acquired milestone count: " + saved.id);
            milestonesOpened = saved.acquiredMilestonesOpened;

            if (saved.acquiredHistory != null && saved.acquiredHistory.Length > 0)
            {
                if (saved.acquiredHistory.Length != AcquiredHistoryAxes.Count)
                    throw new ArgumentException($"Invalid acquired history length ({saved.acquiredHistory.Length}) for {saved.id}.");
                for (int i = 0; i < rawHistory.Length; i++)
                {
                    double v = saved.acquiredHistory[i];
                    if (!double.IsFinite(v) || v < 0)
                        throw new ArgumentException("Invalid acquired history value for " + saved.id);
                    rawHistory[i] = v;
                }
            }

            if (saved.acquiredTraits == null || saved.acquiredTraits.Length == 0) return;
            if (model == null)
                throw new InvalidOperationException("Saved acquired traits require the v4.4 dual-encoder model bundle.");

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in saved.acquiredTraits)
            {
                if (row == null || string.IsNullOrWhiteSpace(row.id) || !row.id.StartsWith(TraitIdPrefix, StringComparison.Ordinal) ||
                    !seenIds.Add(row.id) || string.IsNullOrWhiteSpace(row.title) || row.partIds == null || row.partIds.Length == 0)
                    throw new ArgumentException("Invalid saved acquired trait entry for " + saved.id);

                var deltas = row.personalityDeltas != null && row.personalityDeltas.Length == model.PersonalityAxes.Count
                    ? (float[])row.personalityDeltas.Clone()
                    : new float[model.PersonalityAxes.Count];

                var compiled = CompileDefinition(row.id, row.title, row.awakeningLine ?? string.Empty, row.partIds, deltas, routine, model, out var resolvedLabels);
                if (compiled == null)
                    throw new ArgumentException("Cannot compile saved acquired trait " + row.id + " for " + saved.id);
                if (!traits.Change(compiled, true, side))
                    throw new ArgumentException("Failed to attach restored acquired trait " + row.id + " for " + saved.id);

                records.Add(new Record
                {
                    Id = row.id,
                    Title = row.title,
                    AwakeningLine = row.awakeningLine ?? string.Empty,
                    PartIds = (string[])row.partIds.Clone(),
                    PartLabels = resolvedLabels,
                    PersonalityDeltas = deltas,
                    MilestoneIndex = row.milestoneIndex,
                    Compiled = compiled
                });
            }
            RebuildViews();
        }

        private static ResidentTraitDefinition CompileDefinition(
            string id,
            string title,
            string awakeningLine,
            string[] partIds,
            float[] personalityDeltas,
            ResidentRoutine routine,
            AcquiredTraitDualEncoder model,
            out string[] resolvedLabels)
        {
            var effects = new List<ResidentTraitEffect>(partIds.Length + (personalityDeltas?.Length ?? 0));
            var labels = new List<string>(partIds.Length);
            double netPower = 0;

            for (int i = 0; i < partIds.Length; i++)
            {
                if (!model.TryFindPart(partIds[i], out var part))
                    throw new ArgumentException("Unknown acquired trait effect part: " + partIds[i]);
                var effect = CompilePart(part, routine);
                if (effect != null) effects.Add(effect);
                labels.Add(part.Label);
                netPower += part.Power;
            }

            if (personalityDeltas != null)
            {
                int axisCount = Math.Min(personalityDeltas.Length, model.PersonalityAxes.Count);
                for (int i = 0; i < axisCount; i++)
                {
                    float d = personalityDeltas[i];
                    if (Math.Abs(d) >= 0.01f && float.IsFinite(d))
                        effects.Add(new AcquiredPersonalityBiasEffect(model.PersonalityAxes[i], Math.Clamp(d, -1f, 1f)));
                }
            }

            if (effects.Count == 0)
            {
                resolvedLabels = Array.Empty<string>();
                return null;
            }

            resolvedLabels = labels.ToArray();
            var desc = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(awakeningLine))
            {
                desc.Append('"').Append(awakeningLine).Append('"');
                if (labels.Count > 0) desc.Append('\n');
            }
            for (int i = 0; i < labels.Count; i++)
            {
                if (i > 0) desc.Append(" · ");
                desc.Append(labels[i]);
            }
            return new ResidentTraitDefinition(id, title, desc.ToString(), effects.ToArray(), netPower);
        }

        private static ResidentTraitEffect CompilePart(AcquiredTraitEffectPart part, ResidentRoutine routine)
        {
            switch (part.SoType)
            {
                case "ResidentPerformanceScaleSO":
                    return new AcquiredPerformanceScaleEffect(part.Target, part.Factor);
                case "ResidentNeedProgressTraitSO":
                    if (routine != null && routine.TryFindNeed(part.Target, out int progSlot))
                        return new AcquiredNeedProgressEffect(progSlot, part.Factor);
                    return null;
                case "ResidentNeedReliefTraitSO":
                    if (routine != null && routine.TryFindNeed(part.Target, out int relSlot))
                        return new AcquiredNeedReliefEffect(relSlot, part.Factor);
                    return null;
                case "ResidentMoodScaleSO":
                    return new AcquiredMoodScaleEffect(part.BaseMoodOffset, part.DistressLossScale, part.BreakdownChanceScale);
                default:
                    throw new ArgumentException("Unsupported acquired trait part type: " + part.SoType);
            }
        }

        private void RebuildViews()
        {
            if (records.Count == 0) { cachedView = Array.Empty<AcquiredTraitView>(); return; }
            var list = new AcquiredTraitView[records.Count];
            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                list[i] = new AcquiredTraitView(r.Id, r.Title, r.AwakeningLine, r.PartIds, r.PartLabels, r.PersonalityDeltas, r.MilestoneIndex);
            }
            cachedView = list;
        }

        private sealed class AcquiredPerformanceScaleEffect : ResidentTraitEffect
        {
            private readonly string formulaId;
            private readonly double factor;
            internal AcquiredPerformanceScaleEffect(string formulaId, double factor) { this.formulaId = formulaId; this.factor = factor; }
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.ScalePerformance(formulaId, factor);
            internal override void ApplyLive(ResidentTraitLiveDelta delta) => delta.ScalePerformance(formulaId, factor);
        }

        private sealed class AcquiredNeedProgressEffect : ResidentTraitEffect
        {
            private readonly int slot;
            private readonly double factor;
            internal AcquiredNeedProgressEffect(int slot, double factor) { this.slot = slot; this.factor = factor; }
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.ScaleProgress(slot, factor);
            internal override void ApplyLive(ResidentTraitLiveDelta delta) => delta.ScaleProgress(slot, factor);
        }

        private sealed class AcquiredNeedReliefEffect : ResidentTraitEffect
        {
            private readonly int slot;
            private readonly double factor;
            internal AcquiredNeedReliefEffect(int slot, double factor) { this.slot = slot; this.factor = factor; }
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.ScaleRelief(slot, factor);
            internal override void ApplyLive(ResidentTraitLiveDelta delta) => delta.ScaleRelief(slot, factor);
        }

        private sealed class AcquiredMoodScaleEffect : ResidentTraitEffect
        {
            private readonly double baseMoodOffset, distressLossScale, breakdownChanceScale;
            internal AcquiredMoodScaleEffect(double baseMoodOffset, double distressLossScale, double breakdownChanceScale)
            {
                this.baseMoodOffset = baseMoodOffset;
                this.distressLossScale = distressLossScale;
                this.breakdownChanceScale = breakdownChanceScale;
            }
            internal override void Apply(ResidentTraitModifiers modifiers)
            {
                if (baseMoodOffset != 0) modifiers.AddBaseMood(baseMoodOffset);
                if (distressLossScale != 1) modifiers.ScaleDistressLoss(distressLossScale);
                if (breakdownChanceScale != 1) modifiers.ScaleBreakdownChance(breakdownChanceScale);
            }
            internal override void ApplyLive(ResidentTraitLiveDelta delta)
            {
                if (baseMoodOffset != 0) delta.AddBaseMood(baseMoodOffset);
                if (distressLossScale != 1) delta.ScaleDistressLoss(distressLossScale);
                if (breakdownChanceScale != 1) delta.ScaleBreakdownChance(breakdownChanceScale);
            }
        }

        private sealed class AcquiredPersonalityBiasEffect : ResidentTraitEffect
        {
            private readonly string axisId;
            private readonly double delta;
            internal AcquiredPersonalityBiasEffect(string axisId, double delta) { this.axisId = axisId; this.delta = delta; }
            internal override void Apply(ResidentTraitModifiers modifiers) => modifiers.AddPersonalityBias(axisId, delta);
            internal override void ApplyLive(ResidentTraitLiveDelta d) => d.AddPersonalityBias(axisId, delta);
        }
    }
}
