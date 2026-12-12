using System;
using System.Collections.Generic;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Medicine
{
    public readonly struct MedicalTissueView
    {
        public ItemInstanceView Item { get; }
        public string Donor { get; }
        public double Function { get; }
        internal MedicalTissueView(ItemInstanceView item, TissueMaterial material)
        { Item = item; Donor = material.Donor; Function = material.Health; }
    }
    [Serializable] public sealed class SavedMedicalTissue
    {
        public string instance, tissue, implant, donor, biology;
        public double health, permanentLoss;
    }

    // Medical identity is handed between a body and a physical inventory instance.
    // Inventory alone owns location, freshness, weight and reservation state.
    public sealed class TissueBank
    {
        private readonly ActorPopulation actors;
        private readonly ItemInstances items;
        private readonly Func<string, double> carryingFactor;
        private readonly Dictionary<string, TissueMaterial> tissues = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> definitions = new(StringComparer.Ordinal);
        private bool configured;
        public TissueBank(ActorPopulation actors, ItemInstances items, Func<string, double> carryingFactor = null)
        {
            this.actors = actors ?? throw new ArgumentNullException(nameof(actors)); this.items = items ?? throw new ArgumentNullException(nameof(items));
            this.carryingFactor = carryingFactor ?? (_ => 1);
            items.Changed += RetireDestroyedTissue;
        }
        private void RetireDestroyedTissue(string instance)
        { if (tissues.ContainsKey(instance) && !items.TryRead(instance, out _)) tissues.Remove(instance); }
        internal double CarryingFactor(string clinician) => carryingFactor(clinician);
        internal bool OwnsPopulation(ActorPopulation population) => ReferenceEquals(actors, population);
        public void Configure(IEnumerable<MedicalProcedure> procedures)
        {
            if (configured || tissues.Count != 0) throw new InvalidOperationException("Medical tissue definitions are already bound.");
            foreach (var procedure in procedures)
                for (int i = 0; i < procedure.StageCount; i++)
                {
                    var step = procedure.GetStage(i); string item = step.IndividualInput ?? step.IndividualOutput;
                    if (item == null) continue;
                    if (definitions.TryGetValue(item, out string implant) && implant != step.TissueImplant)
                        throw new ArgumentException("One physical organ item cannot describe conflicting biological tissues: " + item);
                    definitions[item] = step.TissueImplant;
                }
            configured = true;
        }

        public bool CanApply(MedicalStage stage, string patient, string slot)
        {
            if (stage.IndividualOutput != null)
                return actors.TryReadTissue(patient, slot, out var tissue) && tissue.Implant == stage.TissueImplant;
            if (stage.IndividualInput != null)
            {
                foreach (var entry in tissues)
                    if (Compatible(stage, patient, slot, entry.Key, out var view, out _) && !view.Reserved) return true;
                return false;
            }
            return true;
        }
        public void CollectCompatible(MedicalStage stage, string patient, string slot, List<ItemInstanceView> output)
        {
            output.Clear();
            foreach (var entry in tissues)
                if (Compatible(stage, patient, slot, entry.Key, out var view, out _) && !view.Reserved) output.Add(view);
        }
        public bool TryReadChoice(MedicalStage stage, string patient, string slot, string instance, out MedicalTissueView choice)
        {
            choice = default;
            if (!Compatible(stage, patient, slot, instance, out var view, out var material)) return false;
            choice = new MedicalTissueView(view, material); return true;
        }
        private bool Compatible(MedicalStage stage, string patient, string slot, string instance,
            out ItemInstanceView view, out TissueMaterial material)
        {
            material = default; view = default;
            if (instance == null || !tissues.TryGetValue(instance, out var stored) || !items.TryRead(instance, out view) ||
                view.Item != stage.IndividualInput || view.Spoiled || view.Condition <= 0 || stored.Implant != stage.TissueImplant) return false;
            // Outside damage and preservation can reduce function; a new physical ID never repairs tissue.
            material = new TissueMaterial(stored.Identity, stored.Implant, stored.Donor, stored.Biology,
                stored.Health * view.Condition * view.Preservation, stored.PermanentLoss);
            return actors.CanImplantTissue(patient, slot, material);
        }
        public bool TryBook(MedicalStage stage, string patient, string slot, string clinician, string instance,
            double capacityFactor, out MedicalTissueExchange exchange)
        {
            exchange = null;
            string bag = IndividualContainerKey.Character(clinician);
            if (stage.IndividualOutput != null)
            {
                if (!CanApply(stage, patient, slot) || !items.TryReserveCreation(bag, stage.IndividualOutput, clinician, out var output, capacityFactor)) return false;
                exchange = new MedicalTissueExchange(this, stage, patient, slot, clinician, null, default, output); return true;
            }
            if (stage.IndividualInput == null || !Compatible(stage, patient, slot, instance, out var view, out _)) return false;
            if (!items.TryReserve(instance, clinician, view.Container == bag ? null : bag, out var input, capacityFactor)) return false;
            exchange = new MedicalTissueExchange(this, stage, patient, slot, clinician, instance, input, default); return true;
        }
        public bool TryResume(MedicalStage stage, string patient, string slot, string clinician, string instance,
            out MedicalTissueExchange exchange, double capacityFactor = 1)
        {
            exchange = null;
            if (stage.IndividualOutput != null) return TryBook(stage, patient, slot, clinician, null, capacityFactor, out exchange);
            if (stage.IndividualInput == null || !Compatible(stage, patient, slot, instance, out _, out _) ||
                !items.TryResumeReservation(instance, clinician, out var input)) return false;
            exchange = new MedicalTissueExchange(this, stage, patient, slot, clinician, instance, input, default); return true;
        }
        internal bool CanApply(MedicalTissueExchange exchange)
        {
            if (exchange.Stage.IndividualOutput != null) return CanApply(exchange.Stage, exchange.Patient, exchange.Slot);
            return Compatible(exchange.Stage, exchange.Patient, exchange.Slot, exchange.Instance, out var view, out _) &&
                view.Container == IndividualContainerKey.Character(exchange.Clinician) && exchange.Reservation.State == StockReservationState.Held;
        }
        internal bool Apply(MedicalTissueExchange exchange)
        {
            if (exchange.Stage.IndividualOutput != null)
            {
                if (!actors.TryPrepareTissueRemoval(exchange.Patient, exchange.Slot, out var change) ||
                    change.Material.Implant != exchange.Stage.TissueImplant) return false;
                string created = null; ItemInstanceReservation claim = default;
                bool committed = change.TryCommit(apply =>
                {
                    bool result = exchange.Output.TryCreateIf(id =>
                    {
                        if (!apply()) return false;
                        tissues.Add(id, change.Material); return true;
                    }, out created, out claim, carryingFactor(exchange.Clinician));
                    if (result) exchange.Created(created, claim);
                    return result;
                });
                return committed;
            }
            if (!CanApply(exchange) || !Compatible(exchange.Stage, exchange.Patient, exchange.Slot, exchange.Instance, out _, out var tissue) ||
                !actors.TryPrepareTissueImplant(exchange.Patient, exchange.Slot, tissue, out var insertion)) return false;
            bool inserted = insertion.TryCommit(apply =>
            {
                bool result = exchange.Reservation.TryConsumeIf(() =>
                {
                    if (!apply()) return false;
                    tissues.Remove(exchange.Instance); return true;
                });
                if (result) exchange.Consumed();
                return result;
            });
            return inserted;
        }
        public SavedMedicalTissue[] Capture()
        {
            var output = new List<SavedMedicalTissue>();
            foreach (var entry in tissues)
            {
                // Disposal/retirement removes the physical item; no live medical ownership remains.
                if (!items.TryRead(entry.Key, out _)) continue;
                var t = entry.Value;
                output.Add(new SavedMedicalTissue { instance = entry.Key, tissue = t.Identity, implant = t.Implant,
                    donor = t.Donor, biology = t.Biology, health = t.Health, permanentLoss = t.PermanentLoss });
            }
            return output.ToArray();
        }
        public void Restore(SavedMedicalTissue[] rows)
        {
            if (tissues.Count != 0) throw new InvalidOperationException("Tissue records already restored.");
            var validated = new Dictionary<string, TissueMaterial>(StringComparer.Ordinal);
            var identities = new HashSet<string>(StringComparer.Ordinal);
            void Observe(WorldActor actor)
            {
                for (int i = 0; i < actors.Bodies.GetPartCount(actor.Id); i++)
                    if (actors.Bodies.TryReadPart(actor.Id, i, out var part) && actors.TryReadTissue(actor.Id, part.Id, out var tissue) &&
                        !identities.Add(tissue.Identity)) throw new ArgumentException("Duplicated attached tissue.");
            }
            foreach (var actor in actors.Members) Observe(actor);
            foreach (var actor in actors.RemoteMembers) Observe(actor);
            foreach (var row in rows ?? Array.Empty<SavedMedicalTissue>())
            {
                if (row == null || !items.TryRead(row.instance, out var physical) || !definitions.TryGetValue(physical.Item, out var implant) ||
                    implant != row.implant || !identities.Add(row.tissue) || validated.ContainsKey(row.instance))
                    throw new ArgumentException("Missing or duplicated physical tissue.");
                validated.Add(row.instance, new TissueMaterial(row.tissue, row.implant, row.donor, row.biology, row.health, row.permanentLoss));
            }
            var physicalItems = new List<ItemInstanceView>(); items.Collect(null, physicalItems);
            foreach (var physical in physicalItems)
                if (definitions.ContainsKey(physical.Item) && !validated.ContainsKey(physical.Id))
                    throw new ArgumentException("Physical organ is missing its medical identity: " + physical.Id);
            foreach (var row in validated) tissues.Add(row.Key, row.Value);
        }
    }

    public sealed class MedicalTissueExchange
    {
        private readonly TissueBank bank;
        internal MedicalStage Stage { get; }
        internal string Patient { get; }
        internal string Slot { get; }
        internal string Clinician { get; }
        internal ItemCreationReservation Output { get; }
        public string Instance { get; private set; }
        public ItemInstanceReservation Reservation { get; private set; }
        private bool outputPending, ended;
        public bool IsUsable => !ended && (outputPending ? Output.IsUsable(bank.CarryingFactor(Clinician)) : Reservation.State == StockReservationState.Held);
        internal MedicalTissueExchange(TissueBank bank, MedicalStage stage, string patient, string slot, string clinician,
            string instance, ItemInstanceReservation input, ItemCreationReservation output)
        { this.bank = bank; Stage = stage; Patient = patient; Slot = slot; Clinician = clinician; Instance = instance;
            Reservation = input; Output = output; outputPending = stage.IndividualOutput != null; }
        internal bool CanApply => !ended && bank.CanApply(this);
        internal bool Matches(ActorPopulation actors, string clinician, string patient, string slot, MedicalStage stage) =>
            !ended && bank.OwnsPopulation(actors) && Clinician == clinician && Patient == patient && Slot == slot && ReferenceEquals(Stage, stage);
        internal bool Matches(ActorPopulation actors, string patient, string slot, string implant, bool extraction) =>
            !ended && bank.OwnsPopulation(actors) && Patient == patient && Slot == slot && Stage.TissueImplant == implant &&
            (Stage.IndividualOutput != null) == extraction;
        internal bool TryApply() => !ended && bank.Apply(this);
        internal void Created(string id, ItemInstanceReservation claim)
        { Instance = id; Reservation = claim; outputPending = false; ended = true; }
        internal void Consumed() { Instance = null; Reservation = default; ended = true; }
        public void Release()
        {
            if (outputPending && !Output.Release()) throw new InvalidOperationException("Lost surgical output space.");
            outputPending = false;
            if (Reservation.State == StockReservationState.Held && !Reservation.Release()) throw new InvalidOperationException("Lost surgical tissue reservation.");
            ended = true;
        }
    }
}
