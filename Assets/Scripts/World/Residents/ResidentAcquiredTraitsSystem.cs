using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentSystem
    {
        private AcquiredTraitDualEncoder acquiredTraitModel;
        private bool acquiredModelChecked;

        public bool AutoAwakenAcquiredTraits { get; set; } = true;
        public event Action<string, AcquiredTraitView> AcquiredTraitAwakened;

        public AcquiredTraitDualEncoder AcquiredTraitModel
        {
            get
            {
                EnsureAcquiredTraitModelLoaded();
                return acquiredTraitModel;
            }
        }

        public void BindAcquiredTraitModel(AcquiredTraitDualEncoder model)
        {
            acquiredTraitModel = model;
            acquiredModelChecked = true;
        }

        private void EnsureAcquiredTraitModelLoaded()
        {
            if (acquiredModelChecked) return;
            acquiredModelChecked = true;
            AcquiredTraitDualEncoder.TryLoadDefault(out acquiredTraitModel);
        }

        public bool TryRecordLifeExperience(string id, string historyAxisId, double amount)
        {
            int axis = AcquiredHistoryAxes.IndexOf(historyAxisId);
            if (axis < 0 || id == null || !profiles.TryGetValue(id, out var profile)) return false;
            if (!profile.AcquiredTraits.RecordExperience(axis, amount)) return false;
            if (AutoAwakenAcquiredTraits && !advancing && profile.AcquiredTraits.NextMilestoneReady() >= 0)
                TryAwakenAcquiredTrait(id, out _);
            return true;
        }

        public double ReadLifeExperience(string id, string historyAxisId)
        {
            int axis = AcquiredHistoryAxes.IndexOf(historyAxisId);
            return axis >= 0 && id != null && profiles.TryGetValue(id, out var profile)
                ? profile.AcquiredTraits.ReadRaw(axis)
                : 0;
        }

        public bool HasPendingAcquiredAwakening(string id) =>
            id != null && profiles.TryGetValue(id, out var profile) && profile.AcquiredTraits.NextMilestoneReady() >= 0;

        public IReadOnlyList<AcquiredTraitView> ReadAcquiredTraits(string id) =>
            id != null && profiles.TryGetValue(id, out var profile)
                ? profile.AcquiredTraits.Views
                : Array.Empty<AcquiredTraitView>();

        public float[] BuildAcquiredTraitFeatureVector(string id)
        {
            if (id == null || !profiles.TryGetValue(id, out var profile))
                throw new ArgumentException("Unknown character for acquired trait feature extraction: " + id, nameof(id));
            return BuildFeatureVector48(id, profile);
        }

        public bool TryAwakenAcquiredTrait(
            string id,
            out AcquiredTraitView awakened,
            bool ignoreMilestone = false,
            IReadOnlyList<AcquiredTraitEffectPart> extraParts = null,
            IReadOnlyDictionary<string, float> openTags = null)
        {
            awakened = default;
            if (advancing || id == null || !profiles.TryGetValue(id, out var profile) || dormant.ContainsKey(id))
                return false;
            EnsureAcquiredTraitModelLoaded();
            if (acquiredTraitModel == null) return false;

            int milestone = ignoreMilestone
                ? Math.Min(profile.AcquiredTraits.MilestonesOpened, ResidentAcquiredTraits.Milestones.Length - 1)
                : profile.AcquiredTraits.NextMilestoneReady();
            if (milestone < 0) return false;

            var features = BuildFeatureVector48(id, profile);
            profile.AcquiredTraits.CollectOwnedSets(out var ownedParts, out var ownedTitles, out var ownedLines);
            bool allowRare = milestone >= 1 || profile.AcquiredTraits.TotalExperience >= ResidentAcquiredTraits.Milestones[1];
            var result = acquiredTraitModel.Evaluate(
                features,
                ownedPartIds: ownedParts,
                ownedTitles: ownedTitles,
                ownedAwakeningLines: ownedLines,
                allowRare: allowRare,
                extraParts: extraParts,
                openTags: openTags);

            if (!profile.AcquiredTraits.TryAddAwakened(result, milestone, routine, acquiredTraitModel, profile.Traits, profile.Allegiance, out awakened))
                return false;

            agents.TryGetValue(id, out var actor);
            CellCoord? cell = actor?.Worker.Cell ?? LocateCharacter?.Invoke(id);
            if (cell.HasValue && routine?.Journal?.TraitChanged != null)
            {
                string detail = string.IsNullOrWhiteSpace(awakened.AwakeningLine)
                    ? awakened.Title + " 각성"
                    : awakened.Title + " 각성 — \"" + awakened.AwakeningLine + "\"";
                Publish(routine.Journal.TraitChanged, id, detail, cell.Value, actor,
                    personal: actor == null ? profile.Journal : null);
            }
            AcquiredTraitAwakened?.Invoke(id, awakened);
            return true;
        }

        public bool TryEraseAcquiredTrait(string id, string traitId)
        {
            if (advancing || id == null || string.IsNullOrWhiteSpace(traitId) || !profiles.TryGetValue(id, out var profile) || dormant.ContainsKey(id))
                return false;
            if (!profile.AcquiredTraits.TryErase(traitId, profile.Traits, profile.Allegiance, out string title))
                return false;
            agents.TryGetValue(id, out var actor);
            CellCoord? cell = actor?.Worker.Cell ?? LocateCharacter?.Invoke(id);
            if (cell.HasValue && routine?.Journal?.TraitChanged != null)
                Publish(routine.Journal.TraitChanged, id, title + " 망각", cell.Value, actor,
                    personal: actor == null ? profile.Journal : null);
            return true;
        }

        private void ObserveJournalForAcquiredTraits(JournalKind kind, string subject, CellCoord cell, ResidentAgent first, ResidentAgent second)
        {
            if (kind == null || routine?.Journal == null || kind == routine.Journal.TraitChanged) return;
            var j = routine.Journal;
            string axis = null;
            double amount = 0;

            if (kind == j.HarvestCompleted) { axis = AcquiredHistoryAxes.HarvestFarm; amount = 0.45; }
            else if (kind == j.PairedPlay) { axis = AcquiredHistoryAxes.SocialBond; amount = 0.35; }
            else if (kind == j.DistressStarted || kind == j.DistressRecovered) { axis = AcquiredHistoryAxes.DistressEndured; amount = 0.75; }
            else if (kind == j.Plunder) { axis = AcquiredHistoryAxes.PlunderSeen; amount = 0.85; }
            else if (kind == j.CheckoutCompleted) { axis = AcquiredHistoryAxes.ShopTrade; amount = 0.45; }
            else if (kind == j.ReplenishmentCompleted || kind == j.ShipmentDelivered) { axis = AcquiredHistoryAxes.ConstructHaul; amount = 0.40; }
            else if (kind == j.HealthHistory) { axis = AcquiredHistoryAxes.InjuryHealed; amount = 0.70; }
            else if (kind == j.Expedition) { axis = AcquiredHistoryAxes.Expedition; amount = 0.90; }
            else if (kind == j.EquipmentChanged) { axis = AcquiredHistoryAxes.RaidMelee; amount = 0.25; }
            else if (kind == j.FacilityUse) { axis = AcquiredHistoryAxes.CleanHygiene; amount = 0.20; }

            if (axis == null || amount <= 0) return;
            int idx = AcquiredHistoryAxes.IndexOf(axis);
            if (idx < 0) return;

            RecordObservedActor(first?.Id ?? subject, idx, amount, cell);
            if (second != null && second != first)
                RecordObservedActor(second.Id, idx, amount, cell);
        }

        private void RecordObservedActor(string actorId, int axisIndex, double amount, CellCoord cell)
        {
            if (string.IsNullOrEmpty(actorId) || !profiles.TryGetValue(actorId, out var profile)) return;
            profile.AcquiredTraits.RecordExperience(axisIndex, amount);

            int dayHour = ReadDayHour?.Invoke() ?? -1;
            if (dayHour >= 0 && (dayHour >= 21 || dayHour < 5))
                profile.AcquiredTraits.RecordExperience(AcquiredHistoryAxes.IndexOf(AcquiredHistoryAxes.NightWork), 0.15);

            if (fields != null && grid != null && grid.Contains(cell) && fields.TryGetValue("temperature", cell, out float temp))
            {
                if (temp <= 6.0f)
                    profile.AcquiredTraits.RecordExperience(AcquiredHistoryAxes.IndexOf(AcquiredHistoryAxes.ColdWet), 0.20);
                else if (temp >= 34.0f)
                    profile.AcquiredTraits.RecordExperience(AcquiredHistoryAxes.IndexOf(AcquiredHistoryAxes.HeatFurnace), 0.20);
            }
        }

        private float[] BuildFeatureVector48(string id, CharacterProfile profile)
        {
            var vec = new float[48];
            var live = BuildLiveContext(id);

            // 0..4: 5D personality axes [-1..1]
            vec[0] = (float)profile.Traits.ReadPersonalityAxis("axis:bold", in live);
            vec[1] = (float)profile.Traits.ReadPersonalityAxis("axis:warm", in live);
            vec[2] = (float)profile.Traits.ReadPersonalityAxis("axis:formal", in live);
            vec[3] = (float)profile.Traits.ReadPersonalityAxis("axis:optimistic", in live);
            vec[4] = (float)profile.Traits.ReadPersonalityAxis("axis:talkative", in live);

            // 5..11: mood, fixation, 5 core needs [0..1]
            if (agents.TryGetValue(id, out var actor))
            {
                vec[5] = Clamp01((float)actor.Mood.Value);
                vec[6] = actor.Mood.Fixation != null ? 1f : 0f;
                vec[7] = ReadNeedLevel(actor.Needs, "need:hunger", 0.6f);
                vec[8] = ReadNeedLevel(actor.Needs, "need:thirst", 0.6f);
                vec[9] = ReadNeedLevel(actor.Needs, "need:sleep", 0.6f);
                vec[10] = ReadNeedLevel(actor.Needs, "need:fun", 0.6f);
                vec[11] = ReadNeedLevel(actor.Needs, "need:hygiene", 0.7f);
            }
            else
            {
                vec[5] = 0.6f;
                vec[7] = 0.6f; vec[8] = 0.6f; vec[9] = 0.6f; vec[10] = 0.6f; vec[11] = 0.7f;
            }

            // 12..14: injury, illness, wetness (derived safely from available state)
            vec[12] = profile.AcquiredTraits.ReadNormalized(AcquiredHistoryAxes.IndexOf(AcquiredHistoryAxes.InjuryHealed)) * 0.5f;
            vec[13] = 0f;
            vec[14] = profile.AcquiredTraits.ReadNormalized(AcquiredHistoryAxes.IndexOf(AcquiredHistoryAxes.ColdWet)) * 0.4f;

            // 15..19: social affinity & relationship summary
            float maxAff = 0f;
            bool dating = false, married = false, sameHouse = false;
            relationships.VisitBonds((first, second, score, reverse, stage, _, _) =>
            {
                if (first != id && second != id) return;
                float norm = Math.Clamp((first == id ? score : reverse) / 100f, -1f, 1f);
                if (Math.Abs(norm) > Math.Abs(maxAff)) maxAff = norm;
                if (stage == Relationships.PartnershipStage.Dating) dating = true;
                else if (stage == Relationships.PartnershipStage.Married) married = true;
            });
            sameHouse = relationships.Households.TryReadHousehold(id, out _);
            vec[15] = maxAff;
            vec[16] = dating ? 1f : 0f;
            vec[17] = married ? 1f : 0f;
            vec[18] = sameHouse ? 1f : 0f;
            vec[19] = profile.Allegiance == CharacterAllegiance.Ally ? 1f : 0f;

            // 20..23: environmental context (temp_cold, temp_hot, is_night, is_raining)
            if (live.HasCell && fields != null && grid != null && grid.Contains(live.Cell) &&
                fields.TryGetValue("temperature", live.Cell, out float temp))
            {
                vec[20] = temp <= 8.0f ? 1f : 0f;
                vec[21] = temp >= 32.0f ? 1f : 0f;
            }
            vec[22] = live.DayHour >= 0 && (live.DayHour >= 21 || live.DayHour < 5) ? 1f : 0f;
            vec[23] = 0f;

            // 24..47: 24D normalized life history [0..1]
            for (int i = 0; i < AcquiredHistoryAxes.Count; i++)
                vec[24 + i] = profile.AcquiredTraits.ReadNormalized(i);

            return vec;
        }

        private float ReadNeedLevel(ResidentNeeds needs, string needId, float fallback)
        {
            if (needs == null || routine == null || !routine.TryFindNeed(needId, out int slot)) return fallback;
            return Clamp01((float)needs.SatisfactionFraction(slot));
        }

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
    }
}
