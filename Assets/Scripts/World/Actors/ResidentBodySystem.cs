using System;
using System.Collections.Generic;

namespace DungeonStory.World.Residents
{
    public sealed partial class ResidentBodySystem
    {
        private readonly ActorPopulation population;
        private readonly Action<string, string, string> recordPregnancyLoss;
        private readonly BodyAgeClock ages;
        private Dictionary<string, BodyPlan> definitions;
        internal bool TryReadDefinition(string id, out BodyPlan plan)
        {
            plan = null;
            return id != null && definitions != null && definitions.TryGetValue(id, out plan);
        }
        private string defaultPlan, walking;
        private IBodyProtection protection;
        internal void BindProtection(IBodyProtection value)
        {
            if (value == null || protection != null) throw new InvalidOperationException("Body protection is already bound or missing.");
            protection = value;
        }
        private readonly List<ResidentBody> recovering = new();
        public IReadOnlyList<string> PlanIds { get; private set; } = Array.Empty<string>();
        internal bool Configured => definitions != null;
        internal double PhysiologySeconds => ages.Seconds;
        public bool HasContactPathogens { get; private set; }

        internal ResidentBodySystem(ActorPopulation population)
        {
            this.population = population;
            recordPregnancyLoss = RecordPregnancyLoss;
            ages = new BodyAgeClock(population.ParticipatingActors());
        }

        internal void Configure(BodyPlan[] plans, string defaultId, string walkingId)
        {
            if (Configured || plans == null || plans.Length == 0 || population.HasActors ||
                string.IsNullOrWhiteSpace(defaultId) || string.IsNullOrWhiteSpace(walkingId))
                throw new ArgumentException("Invalid or late body catalog registration.");
            var index = new Dictionary<string, BodyPlan>(StringComparer.Ordinal);
            var ids = new List<string>(plans.Length) { defaultId };
            foreach (var plan in plans)
            {
                if (plan == null || !index.TryAdd(plan.Id, plan)) throw new ArgumentException("Missing or repeated body plan.");
                if (plan.Id != defaultId) ids.Add(plan.Id);
            }
            if (!index.ContainsKey(defaultId)) throw new ArgumentException("Unregistered default body: " + defaultId);
            if (readHealthRate == null)
                foreach (var plan in plans)
                    foreach (var illness in plan.Illnesses)
                        if (illness.Gas != null || illness.RecoveryFormula != null)
                            throw new ArgumentException("Bind gas and performance readers before configuring this illness: " + illness.Id);
            definitions = index;
            foreach (var plan in plans) HasContactPathogens |= plan.Health?.Pathogens.Length > 0;
            defaultPlan = defaultId;
            walking = walkingId;
            PlanIds = ids.AsReadOnly();
            RegisterHealthGases();
        }

        internal void CopyDefinitionsTo(ResidentBodySystem target)
        {
            target.definitions = definitions;
            target.defaultPlan = defaultPlan;
            target.walking = walking;
            target.PlanIds = PlanIds;
            target.healthGases = healthGases;
            target.HasContactPathogens = HasContactPathogens;
            target.combatStatusDefinitions = combatStatusDefinitions;
        }

        internal bool TryCreate(string id, string planId, string species, CharacterSex? restoredSex, Random random,
            out ResidentBody body, out CharacterSex sex)
        {
            body = null;
            sex = CharacterSex.Unknown;
            if (!Configured)
            {
                if (planId != null) return false;
                sex = restoredSex ?? (random.NextDouble() < .5 ? CharacterSex.Female : CharacterSex.Male);
                return true;
            }
            if (!definitions.TryGetValue(planId ?? defaultPlan, out var plan)) return false;
            sex = restoredSex ?? plan.GenerateSex(random.NextDouble());
            body = new ResidentBody(plan.AnatomyFor(species, sex), walking, id);
            body.OnPregnancyLost = recordPregnancyLoss;
            body.BindCombatStatuses(combatStatusDefinitions);
            body.InitializeAge(ages);
            return true;
        }

        private ResidentBody Find(string id) => population.TryFind(id, out var actor) ? actor.Body : null;

        public bool UsesBodyPlan(string character, string plan) => plan != null && Find(character)?.Plan.Id == plan;

        public bool TryReadSex(string id, out CharacterSex sex)
        {
            bool found = population.TryFind(id, out var actor);
            sex = found ? actor.Sex : CharacterSex.Unknown;
            return found;
        }

        private ResidentBody Observe(string id) => population.TryFindParticipant(id, out var actor) ? actor.Body : null;
        public int GetPartCount(string resident) => Observe(resident)?.Plan.PartCount ?? 0;

        public bool TryReadPart(string resident, int index, out BodyPartSnapshot part)
        {
            part = default;
            var body = Observe(resident);
            if (body == null || (uint)index >= (uint)body.Plan.PartCount) return false;
            part = body.Read(index);
            return true;
        }

        public bool TryReadPart(string resident, string slot, out BodyPartSnapshot part)
        {
            part = default;
            var body = Observe(resident);
            int index = body?.Plan.FindSlot(slot) ?? -1;
            if (index < 0) return false;
            part = body.Read(index);
            return true;
        }

        public bool TryExplainCapacity(string resident, string capacity, out BodyCapacityCalculation calculation)
        {
            calculation = null;
            var body = Find(resident);
            int index = body?.Plan.FindCapacity(capacity) ?? -1;
            if (index < 0) return false;
            var trace = new BodyCapacityTrace();
            double value = body.Capacity(index, trace);
            calculation = new BodyCapacityCalculation(value, trace);
            return true;
        }

        public bool TryReadCapacity(string resident, string capacity, out double value)
        {
            value = 0;
            var body = Find(resident);
            int index = body?.Plan.FindCapacity(capacity) ?? -1;
            if (index < 0) return false;
            value = body.Capacity(index);
            return true;
        }

        public bool TryReadCapacity(string resident, int index, out string id, out double value)
        {
            id = null;
            value = 0;
            var body = Find(resident);
            if (body == null || (uint)index >= (uint)body.Plan.CapacityCount) return false;
            id = body.Plan.CapacityId(index);
            value = body.Capacity(index);
            return true;
        }

        public bool TryReadVitals(string id, out BodyVitals vitals)
        {
            var body = Find(id);
            vitals = body?.Vitals ?? default;
            return body?.Plan.Physiology != null;
        }

        internal bool TryApplyCombatHit(string id, uint hitSeed, double damageFraction, out BodyPartSnapshot hit)
            => TryApplyParticipantHit(Find(id), hitSeed, damageFraction, out hit);
        internal bool TryApplyParticipantHit(ResidentBody body, uint hitSeed, double damageFraction, out BodyPartSnapshot hit)
        {
            hit = default;
            if (body == null || !body.TryCombatHit(hitSeed, damageFraction, out hit, protection)) return false;
            TrackRecovery(body);
            return true;
        }

        private static bool HasRecoveryWork(ResidentBody body) =>
            body.RecoversBlood || body.HasIllnessWork || body.HasMendingWork || body.PregnancyAdvancing ||
            body.HasCombatRecovery || body.HasHealthRecovery || body.HasGraftWork || body.HasAugmentationWork;

        internal void TrackRecovery(ResidentBody body)
        {
            if (body == null) return;
            // Returning visitors catch up without recording birthdays spent away.
            ages.Schedule(body, null);
            if (body.RecoveryIndex >= 0 || !HasRecoveryWork(body)) return;
            body.RecoveryIndex = recovering.Count;
            recovering.Add(body);
        }

        internal void UntrackRecovery(ResidentBody body)
        {
            if (body == null || body.RecoveryIndex < 0) return;
            int i = body.RecoveryIndex;
            int last = recovering.Count - 1;
            recovering[i] = recovering[last];
            recovering[i].RecoveryIndex = i;
            recovering.RemoveAt(last);
            body.RecoveryIndex = -1;
        }

        internal void AdvancePhysiology(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if (seconds == 0) return;
            ages.Advance(seconds, RecordHealthEvent);
            SampleGases(seconds);
            SampleFlames(seconds);
            for (int i = recovering.Count - 1; i >= 0; i--)
            {
                var body = recovering[i];
                if (body.HasAugmentationWork) body.AdvanceAugmentations(seconds, RecordHealthEvent);
                if (body.HasHealthRecovery) body.AdvanceHealth(seconds, RecordHealthEvent);
                if (body.HasGraftWork) body.AdvanceGrafts(seconds, RecordHealthEvent);
                if (body.PregnancyAdvancing) body.AdvancePregnancy(seconds, RecordHealthEvent);
                if (body.HasCombatRecovery) body.AdvanceCombatRecovery(seconds, protection, RecordHealthEvent);
                if (body.HasKeywordStatuses) body.AdvanceCombatStatuses(seconds, pendingStatusEvents);
                if (body.RecoversBlood) body.RecoverBlood(seconds);
                if (body.HasMendingWork) body.AdvanceMending(seconds, readHealthRate, RecordHealthEvent);
                if (body.IllnessCount != 0) body.AdvanceIllnesses(seconds, readHealthRate, RecordHealthEvent);
                if (!HasRecoveryWork(body)) UntrackRecovery(body);
            }
            FlushCombatStatusEvents();
        }

        public bool TryInjure(string resident, string slot, double amount)
        {
            var body = Find(resident);
            if (body == null || !body.TryChangeHealth(body.Plan.FindSlot(slot), amount, false)) return false;
            TrackRecovery(body);
            return true;
        }

        public bool TryTreat(string resident, string slot, double amount)
        {
            var body = Find(resident);
            return body != null && body.TryChangeHealth(body.Plan.FindSlot(slot), amount, true);
        }

        public bool TrySever(string resident, string slot)
        {
            var body = Find(resident);
            if (body == null || !body.TrySever(body.Plan.FindSlot(slot), RecordHealthEvent)) return false;
            TrackRecovery(body);
            return true;
        }
    }
}
