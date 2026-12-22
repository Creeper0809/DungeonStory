using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Formula identities come from the content catalog; combat reads them instead of naming content.
    internal readonly struct CombatFormulaIds
    {
        internal readonly string Movement, MeleePower, MeleeHit, RangedHit, ArcanePower;
        internal string HitFormula(WeaponAttackKind kind) => kind == WeaponAttackKind.Melee ? MeleeHit : RangedHit;
        internal bool IsConfigured => Movement != null;
        internal CombatFormulaIds(string movement, string meleePower, string meleeHit, string rangedHit, string arcanePower)
        {
            if (string.IsNullOrEmpty(movement) || string.IsNullOrEmpty(meleePower) || string.IsNullOrEmpty(meleeHit) ||
                string.IsNullOrEmpty(rangedHit) || string.IsNullOrEmpty(arcanePower))
                throw new ArgumentException("Combat formulas must all be assigned.");
            Movement = movement; MeleePower = meleePower; MeleeHit = meleeHit; RangedHit = rangedHit; ArcanePower = arcanePower;
        }
    }

    // Connects character combat to existing owners; no magazine, body or inventory state lives here.
    internal sealed class WorldWeaponCombat : IWeaponWorld, IWeaponProjectileDefense, IWeaponTargetPolicy, IAttackPractice
    {
        private readonly GridWorld world;
        private readonly ActorPopulation actors;
        private readonly ActorPerformance performance;
        private readonly ItemInstances items;
        private readonly EquipmentRuntime equipment;
        private readonly Action<string, string> record;
        private readonly Action<string, WeaponEngagement> pull;
        private readonly Action<WeaponOutcome> observe;
        private readonly Func<CombatFormulaIds> formulas;
        private readonly Func<string,CombatantStats?> readStructure;
        private readonly Func<string,uint,WeaponDamage,bool> damageStructure;
        internal WorldWeaponCombat(ActorPopulation actors, ActorPerformance performance, ItemInstances items, EquipmentRuntime equipment,
            Action<string,string> record, Action<string,WeaponEngagement> pull, Func<CombatFormulaIds> formulas, Action<WeaponOutcome> observe=null, Func<string,CombatantStats?> readStructure=null, Func<string,uint,WeaponDamage,bool> damageStructure=null, GridWorld world=null)
        { this.world = world; this.actors = actors; this.performance = performance; this.items = items; this.equipment = equipment; this.record = record; this.pull = pull; this.formulas = formulas ?? throw new ArgumentNullException(nameof(formulas)); this.observe=observe;this.readStructure=readStructure;this.damageStructure=damageStructure; }
        private string AttackFormula(WeaponAttackKind kind)
        {
            return formulas().HitFormula(kind);
        }

        public double AttackInterval(string actor, WeaponAttackKind kind, double seconds) =>
            seconds / performance.AptitudeSpeed(actor, AttackFormula(kind));

        public void CreditAttack(string actor, WeaponAttackKind kind, double interval) =>
            performance.CreditExertion(actor, AttackFormula(kind), interval);
        public bool TryReadCombatant(string id, out CombatantStats value)
        {
            value = default;
            if (!actors.TryReadParticipantHealth(id, out var health) || !actors.Bodies.TryReadCombatVitals(id, out var combat))
            {var structure=readStructure?.Invoke(id);if(!structure.HasValue)return false;value=structure.Value;return true;}
            var f = formulas();
            if (!f.IsConfigured) throw new InvalidOperationException("Weapon combat requires the catalog combat formulas.");
            double accuracy = actors.Bodies.ReadCombatFactor(id, CombatFactor.Accuracy);
            value = new CombatantStats(health.Down, Math.Clamp(combat.Consciousness, 0, 1), performance.ReadAvailableRate(id, f.Movement), combat.Suppression,
                performance.ReadAvailableRate(id, f.MeleePower), performance.ReadAvailableRate(id, f.MeleeHit) * accuracy,
                performance.ReadAvailableRate(id, f.RangedHit) * accuracy, performance.ReadAvailableRate(id, f.ArcanePower),
                attackSpeed: actors.Bodies.ReadCombatFactor(id, CombatFactor.AttackSpeed), canAct: !actors.Bodies.AreCombatActionsBlocked(id) && !actors.Bodies.TryReadCombatControl(id, out _));
            return true;
        }
        public bool TrySpendMana(string actor, double amount) => actors.TrySpendCombatMana(actor, amount);
        public bool CanEngage(WeaponEngagement engagement, string instance, out bool support, out bool safeProjectile)
        {
            support = safeProjectile = false;
            return world == null || engagement.Site != WorldSites.Local ||
                world.CanEngageWithRunes(engagement.Attacker, engagement.Defender, instance, out support, out safeProjectile);
        }
        public bool TryStrike(WeaponEngagement engagement, uint seed, WeaponDamage damage) =>
            actors.TryReadParticipantHealth(engagement.Defender, out _)
                ? actors.TryApplyWeaponDamage(engagement.Defender, seed, new BodyDamage(damage.Amount, damage.Penetration,
                    (BodyDamageKind)damage.Kind, damage.Nonlethal, damage.ArmorWear), out _, engagement.Attacker)
                : damageStructure?.Invoke(engagement.Defender, seed, damage) == true;

        public bool TryApplyWeaponDamage(string target, uint seed, WeaponDamage damage) =>
            actors.TryReadParticipantHealth(target,out _) ? actors.TryApplyWeaponDamage(target, seed, new BodyDamage(damage.Amount, damage.Penetration, (BodyDamageKind)damage.Kind, damage.Nonlethal, damage.ArmorWear), out _) : damageStructure?.Invoke(target,seed,damage)==true;
        public void ApplyWeaponStatus(WeaponEngagement engagement, AmmunitionEffects effects, double potency, double duration, double suppression, WeaponGasExposure airborne)
        {
            string target = engagement.Defender;
            if(!actors.TryReadParticipantHealth(target,out _) && readStructure?.Invoke(target).HasValue==true)return;
            bool Has(AmmunitionEffects flag) => (effects & flag) != 0;
            if (!actors.TryApplyCombatStatus(target, suppression, Has(AmmunitionEffects.Tranquilized) ? duration : 0,
                Has(AmmunitionEffects.ManaBlocked) ? duration : 0, Has(AmmunitionEffects.Burning) ? duration : 0, Has(AmmunitionEffects.Burning) ? potency : 0))
                throw new InvalidOperationException("Missing body for ammunition status: " + target);
            if (Has(AmmunitionEffects.SignalSupport)) actors.TryApplyCombatStatus(engagement.Attacker, 0, 0, 0, 0, 0, potency * 100);
            if (airborne.Amount > 0) actors.TryExposeToGas(target, airborne.Channel, airborne.Amount);
        }
        private sealed class AmmoClaim : IWeaponAmmoClaim
        {
            private readonly StockReservation claim;
            public string Item { get; }
            public int Units { get; }
            internal AmmoClaim(string item, int units, StockReservation claim) { Item = item; Units = units; this.claim = claim; }
            public bool Consume() => claim.Consume();
            public bool Release() => claim.Release();
        }
        public bool TryReserveAmmunition(string actor, string owner, string item, int maximum, out IWeaponAmmoClaim claim)
        {
            claim = null;
            if (!items.TryReserveContents(IndividualContainerKey.Character(actor), owner, item, maximum, out var reservation, out int units)) return false;
            claim = new AmmoClaim(item, units, reservation); return true;
        }
        public bool TryResumeAmmunition(string actor, string owner, string item, int units, out IWeaponAmmoClaim claim)
        {
            if (!TryReserveAmmunition(actor, owner, item, units, out claim)) return false;
            if (claim.Units == units) return true;
            if (!claim.Release()) throw new InvalidOperationException("Cannot roll back magazine restore."); claim = null; return false;
        }
        public bool TryReturnAmmunition(string actor, string item, int units) => items.TryReturnContents(IndividualContainerKey.Character(actor), item, units);
        public bool TryDropWeapon(string actor, string instance, string site, int x, int y) => equipment.TryDropWeapon(actor, instance, site, x, y);
        public void Face(string actor,double x,double y)=>equipment.FaceGuard(actor,x,y);
        public bool TryBlockProjectile(WeaponEngagement engagement,WeaponDamage damage)=>actors.TryReadParticipantHealth(engagement.Defender,out var health) && !health.Down && equipment.TryBlockProjectile(engagement,damage);
        public void PullTarget(string target, WeaponEngagement context)
        {if(actors.TryReadParticipantHealth(target,out _))pull(target,context);else if(readStructure?.Invoke(target).HasValue!=true)throw new InvalidOperationException("Missing weapon pull target: "+target);}
        public void PublishWeaponOutcome(WeaponOutcome outcome)
        {
            observe?.Invoke(outcome);
            if (outcome.Discharge.Amount > 0) actors.TryExposeToGas(outcome.Actor, outcome.Discharge.Channel, outcome.Discharge.Amount);
            if (outcome.AmmunitionDischarge.Amount > 0) actors.TryExposeToGas(outcome.Actor, outcome.AmmunitionDischarge.Channel, outcome.AmmunitionDischarge.Amount);
            if (outcome.Kind == WeaponOutcomeKind.Reloaded || outcome.Kind == WeaponOutcomeKind.Misfire || outcome.Kind == WeaponOutcomeKind.Unavailable)
                record(outcome.Actor, outcome.Reason ?? outcome.Kind.ToString());
        }
    }
}
