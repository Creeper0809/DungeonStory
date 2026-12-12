using System;
using System.Collections.Generic;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Residents
{
    public enum BodyCleanliness { Fresh, Normal, Dusty, Foul }
    public enum HygieneContact { Toilet, Refuse, Carcass, RawMeat, Combat, HotWork, Excavation }
    public enum HygieneItemUse { Handling, ProcessingInput, ProcessingOutput, Harvest }
    public readonly struct HygieneItemContactDefinition
    {
        public readonly string Item;
        public readonly HygieneItemUse Use;
        public readonly HygieneContact Contact;
        public HygieneItemContactDefinition(string item, HygieneItemUse use, HygieneContact contact)
        {
            if (string.IsNullOrWhiteSpace(item) || !Enum.IsDefined(typeof(HygieneItemUse), use) || !Enum.IsDefined(typeof(HygieneContact), contact))
                throw new ArgumentException("Invalid hygiene item contact.");
            Item = item; Use = use; Contact = contact;
        }
    }
    public enum HygieneUse { None, Hands, Body }
    public enum HygieneRisk { Eating, Cooking, Treatment }

    public readonly struct HygieneReading
    {
        public readonly bool Enabled, DirtyHands;
        public readonly double Soil;
        public readonly BodyCleanliness Body;
        internal HygieneReading(bool enabled, bool hands, double soil, BodyCleanliness body)
        { Enabled = enabled; DirtyHands = hands; Soil = soil; Body = body; }
        public string BodyLabel => Body switch { BodyCleanliness.Fresh => "상쾌함", BodyCleanliness.Normal => "보통", BodyCleanliness.Dusty => "땀·먼지", _ => "핏자국·악취" };
    }

    public sealed class HygieneDefinition
    {
        internal readonly double SoilPerSecond, FreshBelow, DustAt, FoulAt, RoughWashResidualSoil;
        internal readonly int ToiletRadius, PreparationRadius;
        internal readonly string[] SensitiveDuties;
        internal readonly string FoodPathogen, WoundPathogen;
        internal readonly double MealDose, TreatmentDose;
        internal readonly double[] ContactSoil;
        private readonly Dictionary<(string,HygieneItemUse),HygieneContact> itemContacts = new();
        private readonly double[] bodyMood;
        internal readonly HygieneContact WasteContact;
        internal bool TryItemContact(string item,HygieneItemUse use,out HygieneContact contact) => itemContacts.TryGetValue((item,use),out contact);
        internal double Mood(BodyCleanliness body) => bodyMood[(int)body];
        public HygieneDefinition(double daySeconds, double dailySoil, double freshBelow, double dustAt, double foulAt,
            int toiletRadius, int preparationRadius, string[] sensitiveDuties, double[] contactSoil,
            string foodPathogen = null, string woundPathogen = null, double mealDose = 0, double treatmentDose = 0,
            HygieneItemContactDefinition[] itemContacts = null, double[] bodyMood = null, HygieneContact wasteContact = HygieneContact.Refuse, double roughWashResidualSoil = .25)
        {
            if (!double.IsFinite(daySeconds) || daySeconds <= 0 || !double.IsFinite(dailySoil) || dailySoil < 0 ||
                !(freshBelow > 0 && freshBelow < dustAt && dustAt < foulAt && foulAt <= 1) ||
                toiletRadius < 1 || preparationRadius < 1 || sensitiveDuties == null ||
                contactSoil == null || contactSoil.Length != Enum.GetValues(typeof(HygieneContact)).Length)
                throw new ArgumentException("Invalid hygiene definition.");
            foreach (var value in contactSoil) if (!double.IsFinite(value) || value < 0 || value > 1) throw new ArgumentException("Invalid contact soil.");
            foreach (var duty in sensitiveDuties) if (string.IsNullOrWhiteSpace(duty)) throw new ArgumentException("Missing hygiene duty.");
            SoilPerSecond = dailySoil / daySeconds; FreshBelow = freshBelow; DustAt = dustAt; FoulAt = foulAt;
            if (!double.IsFinite(mealDose) || mealDose < 0 || !double.IsFinite(treatmentDose) || treatmentDose < 0 ||
                mealDose > 0 && string.IsNullOrWhiteSpace(foodPathogen) || treatmentDose > 0 && string.IsNullOrWhiteSpace(woundPathogen))
                throw new ArgumentException("Hygiene infection needs a registered pathogen and dose.");
            FoodPathogen = foodPathogen; WoundPathogen = woundPathogen; MealDose = mealDose; TreatmentDose = treatmentDose;
            ToiletRadius = toiletRadius; PreparationRadius = preparationRadius;
            SensitiveDuties = (string[])sensitiveDuties.Clone(); ContactSoil = (double[])contactSoil.Clone();
            foreach (var binding in itemContacts ?? Array.Empty<HygieneItemContactDefinition>())
                if (string.IsNullOrWhiteSpace(binding.Item) || !Enum.IsDefined(typeof(HygieneItemUse),binding.Use) ||
                    !Enum.IsDefined(typeof(HygieneContact),binding.Contact) || !this.itemContacts.TryAdd((binding.Item,binding.Use),binding.Contact))
                    throw new ArgumentException("Invalid or duplicate hygiene item contact.");
            this.bodyMood = (double[])(bodyMood ?? new[] { .03, 0, -.03, -.08 }).Clone();
            if (this.bodyMood.Length != Enum.GetValues(typeof(BodyCleanliness)).Length || !Enum.IsDefined(typeof(HygieneContact),wasteContact))
                throw new ArgumentException("Invalid hygiene body-state profile.");
            foreach (double amount in this.bodyMood) if (!double.IsFinite(amount) || Math.Abs(amount)>1) throw new ArgumentException("Invalid hygiene mood amount.");
            if (!double.IsFinite(roughWashResidualSoil) || roughWashResidualSoil < 0 || roughWashResidualSoil > 1)
                throw new ArgumentException("Invalid rough washing residual soil.");
            RoughWashResidualSoil = roughWashResidualSoil;
            WasteContact = wasteContact;
        }
        internal bool RequiresPreparation(string duty) => Array.IndexOf(SensitiveDuties, duty) >= 0;
    }

    [Serializable] public sealed class SavedHygiene
    {
        public bool hands, afterToilet;
        public double soil;
        public int toiletX, toiletY;
    }

    // Cleanliness belongs to the same character profile across visits and recruitment.
    // Ordinary daily soil is integrated lazily; no independent population tick is needed.
    internal sealed class CharacterHygiene
    {
        private bool initialized, hands, afterToilet;
        private double soil, time;
        private CellCoord toilet;
        internal void Advance(double now, HygieneDefinition rule)
        {
            if (rule == null) return;
            if (initialized) soil = Math.Min(1, soil + Math.Max(0, now - time) * rule.SoilPerSecond);
            initialized = true; time = now;
        }
        internal HygieneReading Read(double now, HygieneDefinition rule)
        {
            Advance(now, rule);
            return new HygieneReading(rule != null, hands, soil, rule == null || soil < rule.FreshBelow ? BodyCleanliness.Fresh :
                soil < rule.DustAt ? BodyCleanliness.Normal : soil < rule.FoulAt ? BodyCleanliness.Dusty : BodyCleanliness.Foul);
        }
        internal void Contact(double now, HygieneDefinition rule, HygieneContact kind, CellCoord cell, int units = 1)
        {
            Advance(now, rule);
            if (rule == null) return;
            soil = Math.Min(1, soil + rule.ContactSoil[(int)kind] * units);
            if (kind is HygieneContact.Toilet or HygieneContact.Refuse or HygieneContact.Carcass or HygieneContact.RawMeat) hands = true;
            if (kind == HygieneContact.Toilet) { afterToilet = true; toilet = cell; }
        }
        internal bool TakeToiletReminder(out CellCoord origin)
        { origin = toilet; bool pending = hands && afterToilet; afterToilet = false; return pending; }
        internal void SoilBody(double now, HygieneDefinition rule, double amount)
        {
            Advance(now, rule);
            if (rule != null) soil = Math.Min(1, soil + amount);
        }
        internal void Clean(double now, HygieneDefinition rule, HygieneUse use)
        {
            Advance(now, rule); hands = false; afterToilet = false;
            if (use == HygieneUse.Body) soil = 0;
        }
        internal void RoughWash(double now, HygieneDefinition rule)
        {
            Advance(now, rule);
            if (rule == null) return;
            hands = false; afterToilet = false; soil = Math.Min(soil, rule.RoughWashResidualSoil);
        }
        internal SavedHygiene Capture(double now, HygieneDefinition rule)
        {
            Advance(now, rule);
            return new SavedHygiene { hands = hands, soil = soil, afterToilet = afterToilet, toiletX = toilet.X, toiletY = toilet.Y };
        }
        internal void Restore(SavedHygiene saved, double now)
        {
            if (saved == null || !double.IsFinite(saved.soil) || saved.soil < 0 || saved.soil > 1 || saved.afterToilet && !saved.hands)
                throw new ArgumentException("Invalid character hygiene.");
            hands = saved.hands; soil = saved.soil; afterToilet = saved.afterToilet;
            toilet = new CellCoord(saved.toiletX, saved.toiletY); initialized = true; time = now;
        }
    }

    public sealed partial class ResidentSystem
    {
        public event Action<string, HygieneRisk, string, string, double> UnwashedContact;
        public bool TryReadHygiene(string id, out HygieneReading reading)
        {
            reading = default;
            if (id == null || !profiles.TryGetValue(id, out var profile)) return false;
            reading = profile.Hygiene.Read(journalTime, routine?.Hygiene); return true;
        }
        internal bool ReportHygieneContact(string id, HygieneContact kind, CellCoord cell)
        {
            if (!Enum.IsDefined(typeof(HygieneContact), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (id == null || !profiles.TryGetValue(id, out var profile)) return false;
            profile.Hygiene.Contact(journalTime, routine?.Hygiene, kind, cell); return true;
        }
        internal bool ReportHygieneContact(string id, HygieneContact kind) => LocateCharacter?.Invoke(id) is { } cell && ReportHygieneContact(id, kind, cell);
        internal bool ReportHygieneItemContact(string actor,string item,HygieneItemUse use,int units,CellCoord? cell = null)
        {
            if (units <= 0 || string.IsNullOrWhiteSpace(item) || routine?.Hygiene == null ||
                !routine.Hygiene.TryItemContact(item,use,out var contact)) return false;
            var location = cell ?? LocateCharacter?.Invoke(actor);
            if (!location.HasValue || actor == null || !profiles.TryGetValue(actor,out var profile)) return false;
            profile.Hygiene.Contact(journalTime,routine.Hygiene,contact,location.Value,units);
            return true;
        }
        internal void ReportHygieneWasteContact(string actor,int units)
        {
            if (units<=0 || routine?.Hygiene == null || actor == null || !profiles.TryGetValue(actor,out var profile) || LocateCharacter?.Invoke(actor) is not { } cell) return;
            profile.Hygiene.Contact(journalTime,routine.Hygiene,routine.Hygiene.WasteContact,cell,units);
        }
        internal void ApplyHygieneRisk(string source, HygieneRisk kind, string recipient)
        {
            bool dirtyHands = TryReadHygiene(source, out var reading) && reading.Enabled && reading.DirtyHands;
            bool dirtyPatient = kind == HygieneRisk.Treatment && TryReadHygiene(recipient,out var patient) && patient.Enabled && patient.Body == BodyCleanliness.Foul;
            if (routine?.Hygiene != null && (dirtyHands || dirtyPatient))
            {
                var rule = routine.Hygiene;
                UnwashedContact?.Invoke(source, kind, recipient, kind == HygieneRisk.Treatment ? rule.WoundPathogen : rule.FoodPathogen,
                    kind == HygieneRisk.Treatment ? rule.TreatmentDose : rule.MealDose);
            }
        }
        internal void CompleteHygiene(ResidentAgent actor, HygieneUse use)
        {
            if (use == HygieneUse.None) return;
            profiles[actor.Id].Hygiene.Clean(journalTime, routine?.Hygiene, use);
        }
        internal void CompleteRoughWash(ResidentAgent actor) =>
            profiles[actor.Id].Hygiene.RoughWash(journalTime, routine?.Hygiene);
        internal void ExpendPrimitiveHygiene(ResidentAgent actor, int legacyNeed, double amount)
        {
            if (amount <= 0) return;
            if (routine?.Hygiene != null) profiles[actor.Id].Hygiene.SoilBody(journalTime, routine.Hygiene, amount);
            else if (legacyNeed >= 0) actor.Needs.Expend(legacyNeed, amount);
        }
        internal bool TryPrepareHands(ResidentAgent actor, CellCoord origin, bool afterToilet = false)
        {
            var rule = routine?.Hygiene;
            if (rule == null || !TryReadHygiene(actor.Id, out var reading) || !reading.DirtyHands) return false;
            foreach (var activity in routine.Activities)
                if (activity.Executor is ResidentFacilityUseExecutor use && use.Hygiene == HygieneUse.Hands)
                {
                    string status = actor.CareStatus;
                    bool prepared = TryBookService(actor, use.Request, activity, origin,
                        afterToilet ? rule.ToiletRadius : rule.PreparationRadius, afterToilet);
                    if (!prepared) actor.CareStatus = status;
                    return prepared;
                }
            return false;
        }
        private bool TryAfterToiletWash(ResidentAgent actor) => routine?.Hygiene != null &&
            profiles[actor.Id].Hygiene.TakeToiletReminder(out var origin) && TryPrepareHands(actor, origin, true);
        private bool NeedsStationPreparation(ResidentAgent actor)
        {
            var hygiene = routine?.Hygiene;
            if (hygiene == null) return false;
            if (hygiene.RequiresPreparation(actor.StationKind)) return true;
            // A general production queue can switch between meals and other goods.
            // Resolve the current assignment without moving it to another work queue.
            return actor.StationOptions.PreparationDuty?.Invoke(actor.Id, actor.Target) is string duty &&
                hygiene.RequiresPreparation(duty);
        }
        internal bool TryPrepareStationHands(ResidentAgent actor)
        {
            if (!TryReadHygiene(actor.Id, out var reading) || !reading.DirtyHands || !NeedsStationPreparation(actor)) return false;
            if (journalTime < actor.HandPreparationRetry && actor.HandPreparationLayout == Services.LayoutRevision) return false;
            actor.HandPreparationRetry = journalTime + 1;
            actor.HandPreparationLayout = Services.LayoutRevision;
            return TryPrepareHands(actor, actor.Worker.Cell);
        }
        internal bool TryPrepareTreatmentHands(string actor) => agents.TryGetValue(actor, out var person) &&
            (person.Activity?.Executor is ResidentFacilityUseExecutor use && use.Hygiene == HygieneUse.Hands || TryPrepareHands(person, person.Worker.Cell));
        internal bool TryReadCookingExposure(string actor, out string pathogen, out double dose)
        {
            pathogen = null; dose = 0;
            if (!TryReadHygiene(actor, out var reading) || !reading.Enabled || !reading.DirtyHands || routine.Hygiene.MealDose <= 0) return false;
            pathogen = routine.Hygiene.FoodPathogen; dose = routine.Hygiene.MealDose; return true;
        }
        internal void ReportStationHygieneRisk(ResidentAgent actor)
        {
            if (NeedsStationPreparation(actor))
                ApplyHygieneRisk(actor.Id, HygieneRisk.Cooking, actor.Id);
        }
    }
}
