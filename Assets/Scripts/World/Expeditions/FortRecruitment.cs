using System;
using DungeonStory.World.Inventory;
using DungeonStory.World.Production;

namespace DungeonStory.World.Expeditions
{
    // One training station. Personnel include deployed survivors; deployment is not a vacancy.
    internal sealed class FortRecruitment : IProductionBatchSource
    {
        private readonly string site, ration;
        private readonly FortRecruitmentDefinition definition;
        private readonly IFortRecruitmentEquipment equipment;
        private readonly Func<StockInventory> pantry;
        private readonly Func<int> personnel;
        private readonly Action<string> admit;
        private readonly ProductionRefillPlan refill;
        private ProductionOrder order;
        private Reservation reservation;
        private SavedFortRecruitment pendingRestore;
        private int manpower;
        private long sequence;
        private double elapsed;
        private string actor, reason;
        public int UnitsPerBatch => 1;
        internal string Id => definition.Id;
        internal int Manpower => manpower;
        internal int ManpowerLimit => definition.Manpower;
        private int incomingManpower;

        internal FortRecruitment(string site, string ration, FortRecruitmentDefinition definition,
            IFortRecruitmentEquipment equipment, Func<StockInventory> pantry, Func<int> personnel, Action<string> admit,
            SavedFortRecruitment saved = null)
        {
            this.site = site; this.ration = ration; this.definition = definition;
            this.equipment = equipment ?? throw new ArgumentException("Recruitment equipment port is missing: " + site);
            this.pantry = pantry; this.personnel = personnel; this.admit = admit;
            refill = new ProductionRefillPlan(definition.TargetGarrison - 1, definition.TargetGarrison);
            manpower = definition.Manpower;
            if (saved != null)
            {
                if (saved.manpower < 0 || saved.manpower > definition.Manpower || saved.sequence < 0 ||
                    !double.IsFinite(saved.elapsed) || saved.elapsed < 0 || saved.elapsed >= definition.TrainingSeconds ||
                    (saved.active ? saved.sequence == 0 || saved.actor != Identity(saved.sequence) || string.IsNullOrEmpty(saved.weapon) || saved.paused :
                        saved.elapsed != 0 || !string.IsNullOrEmpty(saved.actor) || !string.IsNullOrEmpty(saved.weapon)))
                    throw new ArgumentException("Invalid fortress training state: " + site);
                var savedGear = saved.equipment ?? Array.Empty<string>();
                if (saved.active ? savedGear.Length != definition.AdditionalEquipment.Count : savedGear.Length != 0)
                    throw new ArgumentException("Saved training equipment does not match its loadout: " + site);
                var gearKeys = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
                if (saved.active) gearKeys.Add(saved.weapon);
                foreach (var instance in savedGear)
                    if (string.IsNullOrWhiteSpace(instance) || !gearKeys.Add(instance)) throw new ArgumentException("Invalid saved training equipment: " + site);
                manpower = saved.manpower; sequence = saved.sequence; elapsed = saved.elapsed;
                if (saved.paused) refill.Pause();
                if (saved.active) { actor = saved.actor; pendingRestore = saved; }
            }
        }
        private string Identity(long number) => $"fort-recruit:{site.Length}:{site}:{definition.Id.Length}:{definition.Id}:{number}";
        private string Owner => "training:" + actor;
        private ProductionSupply Supply => new(personnel(), order?.InProgress ?? 0);
        internal FortRecruitmentView Read() => new(personnel(), definition, pantry().UsableCount(ration),
            equipment.Available(site, definition.WeaponItem), manpower, order?.InProgress ?? (pendingRestore != null ? 1 : 0),
            elapsed, refill.Paused, reason, actor);

        internal void SetPaused(bool paused)
        {
            if (pendingRestore != null) throw new InvalidOperationException("Training restore has not finished.");
            if (paused)
            {
                Stop(); refill.Pause(); reason = "훈련 중지 · 자원 예약 해제";
            }
            else { refill.Configure(definition.TargetGarrison - 1, definition.TargetGarrison); reason = null; }
        }
        internal void Advance(double seconds, bool blocked)
        {
            if (pendingRestore != null) throw new InvalidOperationException("Training restore has not finished.");
            if (blocked) { Stop(); reason = "거점 제압 또는 교전 중"; return; }
            if (order?.InputsExpired == true) { Stop(); reason = "훈련 식량 부패 · 예약 해제"; return; }
            refill.Observe(Supply);
            if (order == null)
            {
                if (!refill.CanStart(Supply, 1)) return;
                if (manpower == 0) { reason = "징집 여력 부족"; return; }
                if (pantry().Available(ration) < definition.FoodPerRecruit) { reason = "식량 부족"; return; }
                if (equipment.Available(site, definition.WeaponItem) == 0) { reason = "무기 부족"; return; }
                actor = Identity(checked(sequence + 1));
                var next = new ProductionOrder(1);
                if (!next.TryStart(0, new ProductionBatchInputs(this), Owner))
                { actor = null; reason = "훈련 물자 예약 거절"; return; }
                sequence++; order = next; elapsed = 0; reason = null;
                // Starting a batch does not credit time from before its reservation.
                return;
            }
            elapsed = Math.Min(definition.TrainingSeconds, elapsed + seconds);
            if (elapsed < definition.TrainingSeconds) return;
            if (!order.TryFinish())
            { var failure = reason; Stop(); refill.Pause(); reason = "훈련 완료 거절 · " + failure; return; }
            admit(actor);
            order = null; reservation = null; actor = null; elapsed = 0; reason = "훈련 완료 · 수비대 편입";
        }
        public bool TryReserve(string owner, out IStockOperation materials)
        {
            materials = null;
            if (manpower <= 0 || !pantry().TryReserve(owner, ration, definition.FoodPerRecruit, out var food)) return false;
            IFortRecruitmentKit kit = null;
            bool prepared = definition.AdditionalEquipment.Count == 0
                ? equipment.TryReserve(site, definition.WeaponItem, actor, owner, pendingRestore?.weapon, out kit, definition.EquipmentCapacity, definition.Species)
                : equipment is IFortRecruitmentLoadoutEquipment loadouts && loadouts.TryReserveLoadout(site, definition.WeaponItem, actor, owner,
                    pendingRestore?.weapon, definition.AdditionalEquipment, pendingRestore?.equipment, out kit, definition.EquipmentCapacity, definition.Species);
            if (!prepared)
            {
                if (!food.Release()) throw new InvalidOperationException("Cannot release refused training food.");
                return false;
            }
            materials = reservation = new Reservation(this, food, kit);
            return true;
        }
        private void Stop()
        {
            if (order != null) order.Cancel();
            order = null; reservation = null; actor = null; elapsed = 0;
        }
        internal void FinishRestore()
        {
            if (pendingRestore == null) return;
            order = new ProductionOrder(1);
            if (!order.TryStart(0, new ProductionBatchInputs(this), Owner))
                throw new ArgumentException("Saved training inputs cannot be resumed: " + site);
            pendingRestore = null;
        }
        internal SavedFortRecruitment Capture()
        {
            if (pendingRestore != null) throw new InvalidOperationException("Training restore has not finished.");
            if (order?.InputsExpired == true) Stop();
            return new SavedFortRecruitment { program = definition.Id, manpower = manpower, sequence = sequence, elapsed = elapsed,
                paused = refill.Paused, active = order != null, actor = actor, weapon = reservation?.Kit.Instance, equipment = reservation == null ? null : new System.Collections.Generic.List<string>(reservation.Kit.AdditionalInstances).ToArray() };
        }
        internal bool TryReserveManpower(int units, int target, out IStockOperation operation)
        {
            operation = null;
            if (!CanProduceManpower(units, target)) return false;
            incomingManpower += units; operation = new ManpowerReceipt(this, units); return true;
        }
        internal bool CanProduceManpower(int units, int target) => units > 0 && units <= Math.Min(target, definition.Manpower) - manpower - incomingManpower;
        private sealed class ManpowerReceipt : IStockOperation
        {
            private readonly FortRecruitment owner; private readonly int units; private bool closed;
            internal ManpowerReceipt(FortRecruitment owner, int units) { this.owner = owner; this.units = units; }
            public StockReservationState State => closed ? StockReservationState.Closed : StockReservationState.Held;
            public bool Consume() { if (closed) return false; owner.incomingManpower -= units; owner.manpower += units; closed = true; return true; }
            public bool Release() { if (closed) return false; owner.incomingManpower -= units; closed = true; return true; }
        }
        private sealed class Reservation : IStockOperation
        {
            private readonly FortRecruitment owner;
            private readonly StockReservation food;
            internal readonly IFortRecruitmentKit Kit;
            private bool closed;
            internal Reservation(FortRecruitment owner, StockReservation food, IFortRecruitmentKit kit)
            { this.owner = owner; this.food = food; Kit = kit; }
            public StockReservationState State => closed ? StockReservationState.Closed : food.State;
            public bool Consume()
            {
                // The exclusive world tick prevents interleaving. Commission moves only the reserved
                // physical weapon; the held food is checked before creating the character.
                if (closed || food.State != StockReservationState.Held || owner.manpower <= 0) return false;
                if (!Kit.Commission(out var failure)) { owner.reason = failure; return false; }
                if (!food.Consume()) throw new InvalidOperationException("Reserved training food changed during commission.");
                owner.manpower--; closed = true; return true;
            }
            public bool Release()
            {
                if (closed) return false;
                bool weapon = Kit.Release(), meal = food.Release();
                if (!weapon || !meal) throw new InvalidOperationException("Training reservation release failed: " + owner.site);
                closed = true; return true;
            }
        }
    }
}
