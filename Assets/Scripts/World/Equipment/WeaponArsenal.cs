using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Inventory;

namespace DungeonStory.World.Equipment
{
    public interface IWeaponTargetPolicy
    {
        bool CanEngage(WeaponEngagement engagement, string instance, out bool support, out bool safeProjectile);
        bool TryStrike(WeaponEngagement engagement, uint seed, WeaponDamage damage);
    }

    [Serializable] public sealed class SavedWeaponUse
    {
        public string instance, actor, ammunition, reloadItem;
        public int quality = 2, mode, verb, loaded, reserved;
        public double reloadRemaining, cooldown, power = 100;
        public uint random;
        public bool hasStarted;
    }
    internal readonly struct WornWeapon
    {
        internal readonly string Instance;
        internal readonly WeaponSpec Spec;
        internal readonly double Condition;
        internal WornWeapon(string instance, WeaponSpec spec, double condition) { Instance = instance; Spec = spec; Condition = condition; }
    }
    internal sealed class WeaponArsenal : ICharacterWeaponUse, IWeaponCommands
    {
        private sealed class Use
        {
            internal string Instance, Actor, Ammunition;
            internal WeaponQuality Quality = WeaponQuality.Normal;
            internal WeaponFireMode Mode;
            internal int Verb, Loaded;
            internal double ReloadRemaining, Cooldown, Power = 100;
            internal uint Random;
            internal bool Engaged;
            internal bool HasStarted;
            internal IWeaponAmmoClaim Reload;
            internal string LastFailure;
            internal WeaponEngagement LastEngagement;
        }
        private readonly ItemInstances items;
        private readonly Func<string, WornWeapon> worn;
        private readonly Func<string, WeaponSpec> definition;
        private readonly Predicate<string> canCommand;
        private readonly Func<WeaponEngagement,double,bool> prepareWeapon;
        private readonly Action<string> cancelSwitch;
        private readonly Action<double> advanceHandling;
        private readonly Func<string,double,WeaponSpec> engagementWeapon;
        private readonly Dictionary<string,long> advancedActors = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Use> uses = new(StringComparer.Ordinal);
        private readonly Queue<WeaponOutcome> outcomes = new();
        private IWeaponWorld world;
        private IAttackPractice practice;
        private long generation, sequence;
        internal WeaponArsenal(ItemInstances items, Func<string, WornWeapon> worn, Func<string, WeaponSpec> definition, Predicate<string> canCommand,
            Func<WeaponEngagement,double,bool> prepareWeapon, Action<string> cancelSwitch, Action<double> advanceHandling,
            Func<string,double,WeaponSpec> engagementWeapon)
        { this.items = items; this.worn = worn; this.definition = definition; this.canCommand = canCommand;
            this.prepareWeapon=prepareWeapon;this.cancelSwitch=cancelSwitch;this.advanceHandling=advanceHandling;this.engagementWeapon=engagementWeapon; }
        internal long ReadLoadedAmmunitionMassGrams(string container,Func<string,int> itemMassGrams)
        {
            if(itemMassGrams==null)throw new ArgumentNullException(nameof(itemMassGrams));
            if(container==null)return 0;
            long grams=0;
            foreach(var use in uses.Values)
            {
                if(use.Loaded<=0 || !items.TryRead(use.Instance,out var physical) || physical.Container!=container)continue;
                int unitMass=itemMassGrams(use.Ammunition);
                if(unitMass<=0)throw new ArgumentException("Missing loaded ammunition mass: "+use.Ammunition);
                grams=checked(grams+(long)unitMass*use.Loaded);
            }
            return grams;
        }
        public bool TryReadEngagementWeapon(string actor,double distance,out WeaponSpec definition)
        {
            definition=null;
            if(actor==null || !double.IsFinite(distance) || distance<0)return false;
            definition=engagementWeapon(actor,distance);return definition!=null;
        }
        internal void Bind(IWeaponWorld value)
        {
            if (value == null || world != null) throw new InvalidOperationException("Weapon world already bound.");
            world = value;
            practice = value as IAttackPractice;
        }
        private double AttackInterval(string actor, in WeaponVerb verb) =>
            practice?.AttackInterval(actor, verb.Kind, verb.Seconds) ?? verb.Seconds;
        public bool TryReadWeapon(string actor, out WeaponUseView view)
        {
            view = default; var weapon = worn(actor); if (weapon.Spec == null) return false;
            uses.TryGetValue(weapon.Instance, out var u);
            view = new WeaponUseView(weapon.Instance, weapon.Spec, u?.Quality ?? WeaponQuality.Normal, weapon.Spec.Material,
                u?.Mode ?? FirstMode(weapon.Spec), u?.Verb ?? 0, u?.Ammunition, u?.Loaded ?? 0, u?.Reload?.Units ?? 0,
                u?.ReloadRemaining ?? 0, weapon.Condition, u?.Power ?? 100); return true;
        }
        private static WeaponFireMode FirstMode(WeaponSpec spec) => spec.Supports(WeaponFireMode.Aimed) ? WeaponFireMode.Aimed : spec.Supports(WeaponFireMode.Rapid) ? WeaponFireMode.Rapid : WeaponFireMode.Suppressive;
        private Use State(string actor, WornWeapon weapon)
        {
            if (!uses.TryGetValue(weapon.Instance, out var u))
                uses.Add(weapon.Instance, u = new Use { Instance = weapon.Instance, Actor = actor, Mode = FirstMode(weapon.Spec) });
            if (u.Actor != actor) { CancelReload(u, true); u.Actor = actor; u.Engaged = false; }
            return u;
        }
        internal int SelectedVerb(string instance) => instance!=null && uses.TryGetValue(instance,out var state)?state.Verb:0;
        internal int LoadedRounds(string instance) => instance!=null && uses.TryGetValue(instance,out var state)?state.Loaded:0;
        internal int ReservedRounds(string instance) => instance!=null && uses.TryGetValue(instance,out var state)?state.Reload?.Units??0:0;
        internal string SelectedAmmunition(string instance) => instance!=null && uses.TryGetValue(instance,out var state)?state.Ammunition:null;
        internal bool CanContinueWeapon(string actor) => world!=null && world.TryReadCombatant(actor,out var state) && !state.Down && state.CanAct;
        internal void AdvanceTime(double seconds)
        {
            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            generation++;
            advanceHandling(seconds);
            foreach (var u in uses.Values)
            {
                if (u.Cooldown > 0 && world != null && world.TryReadCombatant(u.Actor, out var timing))
                    u.Cooldown = Math.Max(0, u.Cooldown - seconds * (timing.CanAct ? timing.AttackSpeed : 0));
                if (u.Reload == null && !u.Engaged) continue;
                var current = worn(u.Actor);
                if (current.Instance != u.Instance || world == null || !world.TryReadCombatant(u.Actor, out var actor) || actor.Down || !actor.CanAct)
                { CancelReload(u, true); u.Engaged = false; continue; }
                if (u.Reload == null) continue;
                u.ReloadRemaining = Math.Max(0, u.ReloadRemaining - seconds);
                if (u.ReloadRemaining > 0) continue;
                var claim = u.Reload;
                if (!claim.Consume()) throw new InvalidOperationException("Cannot consume a reserved magazine reload.");
                u.Loaded += claim.Units; u.Ammunition = claim.Item; u.Reload = null;
                Publish(u, WeaponOutcomeKind.Reloaded, default, default, 0, default, "장전 완료");
            }
        }
        private bool BeginReload(Use u, WeaponSpec spec, out string reason)
        {
            if (u.Reload != null) return Fail("이미 장전 중입니다.", out reason);
            if (spec.Verbs[u.Verb].Kind != WeaponAttackKind.Projectile || u.Loaded >= spec.MagazineCapacity) return Fail("이 무기는 지금 장전할 수 없습니다.", out reason);
            foreach (var ammo in spec.Ammunition)
            {
                if (u.Ammunition != null && u.Ammunition != ammo.Item) continue;
                if (!world.TryReserveAmmunition(u.Actor, ReloadOwner(u.Instance), ammo.Item, spec.MagazineCapacity - u.Loaded, out var claim)) continue;
                u.Reload = claim; u.ReloadRemaining = spec.ReloadSeconds;
                Publish(u, WeaponOutcomeKind.ReloadStarted, default, default, 0, default, "장전 시작"); reason = null; return true;
            }
            return Fail("소지품에 호환 탄약의 미예약 물량이 없습니다.", out reason);
        }
        private void CancelReload(Use u, bool publish)
        {
            if (u.Reload == null) return;
            if (!u.Reload.Release()) throw new InvalidOperationException("Cannot release a magazine reservation.");
            u.Reload = null; u.ReloadRemaining = 0;
            if (publish) Publish(u, WeaponOutcomeKind.ReloadCancelled, default, default, 0, default, "장전 중단 · 탄약 예약 해제");
        }
        public void InterruptWeapon(string actor)
        {
            cancelSwitch(actor);
            SuspendWeapon(actor);
        }
        internal void SuspendWeapon(string actor)
        { foreach(var use in uses.Values)if(use.Actor==actor){CancelReload(use,true);use.Engaged=false;} }
        internal void ForgetActor(string actor, string container)
        {
            cancelSwitch(actor);
            advancedActors.Remove(actor);
            var removed = new List<string>();
            foreach (var pair in uses) if (items.TryRead(pair.Key, out var possession)
                ? possession.Container == container : pair.Value.Actor == actor)
            { CancelReload(pair.Value, false); removed.Add(pair.Key); }
            foreach (var id in removed) uses.Remove(id);
        }
        public void AdvanceWeapon(WeaponEngagement context, double seconds)
        {
            if(world is IWeaponProjectileDefense facing)facing.Face(context.Attacker,context.ToX-context.FromX,context.ToY-context.FromY);

            if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
            if(string.IsNullOrWhiteSpace(context.Attacker) || string.IsNullOrWhiteSpace(context.Defender) || string.IsNullOrWhiteSpace(context.Site))
                throw new ArgumentException("Invalid weapon engagement.",nameof(context));
            if(world==null)return;
            if(advancedActors.TryGetValue(context.Attacker,out long advanced) && advanced==generation)return;
            advancedActors[context.Attacker]=generation;
            if (!world.TryReadCombatant(context.Attacker, out var attacker) || !world.TryReadCombatant(context.Defender, out var defender) || attacker.Down || !attacker.CanAct || attacker.AttackSpeed == 0 || defender.Down)
            { InterruptWeapon(context.Attacker); return; }
            var targeting = world as IWeaponTargetPolicy;
            bool support = false, safeProjectile = false;
            var weapon = worn(context.Attacker);
            if (targeting != null && weapon.Spec != null &&
                !targeting.CanEngage(context, weapon.Instance, out support, out safeProjectile)) return;
            // A support shot must keep the selected support weapon through the entire engagement.
            if (!support)
            {
                if (!prepareWeapon(context, seconds)) return;
                weapon = worn(context.Attacker);
            }
            if (weapon.Spec == null) return;
            var u = State(context.Attacker, weapon);
            u.LastEngagement = context;
            var spec = weapon.Spec; var verb = spec.Verbs[u.Verb];
            if (targeting != null && !targeting.CanEngage(context, weapon.Instance, out support, out safeProjectile) ||
                !spec.TryReadRange(context.Distance, out var range) || !context.HasLineOfSight ||
                context.FriendlyFireRisk && !context.ForceFire && !safeProjectile)
            { u.Engaged = false; return; }
            if (!u.Engaged)
            {
                u.Engaged = true;
                if (!u.HasStarted)
                {
                    u.HasStarted = true;
                    u.Cooldown = Math.Max(0, AttackInterval(u.Actor, in verb) - seconds * attacker.AttackSpeed);
                }
            }
            if (u.Reload != null || u.Cooldown > 0) return;
            if (verb.Kind == WeaponAttackKind.Projectile && u.Loaded == 0)
            { if (!BeginReload(u, spec, out var reason)) Unavailable(u, reason); return; }
            if (!world.TrySpendMana(context.Attacker, spec.ManaCost)) { Unavailable(u, "마나가 부족하거나 마나 사용이 봉쇄됐습니다."); return; }
            var tuning = spec.TraitTuning;
            int rounds = verb.Kind == WeaponAttackKind.Projectile ? ((spec.Traits & WeaponTraits.RepeatingBurst) != 0 && u.Mode == WeaponFireMode.Rapid ? Math.Min(tuning.BurstRounds, u.Loaded) : 1) : 0;
            AmmunitionSpec ammunition = null;
            if (rounds != 0)
            {
                foreach (var candidate in spec.Ammunition) if (candidate.Item == u.Ammunition) ammunition = candidate;
                if (ammunition == null) throw new InvalidOperationException("Loaded magazine refers to incompatible ammunition.");
                u.Loaded -= rounds;
            }
            u.LastFailure = null;
            bool powered = (spec.Traits & WeaponTraits.Powered) != 0;
            double power = powered ? u.Power > 0 ? tuning.PoweredMultiplier : tuning.DepletedMultiplier : 1;
            if (powered && u.Power > 0) u.Power = Math.Max(0, u.Power - tuning.PowerCost);
            double interval = AttackInterval(u.Actor, in verb);
            u.Cooldown = interval;
            var band = range.Band;
            double chance = verb.Kind == WeaponAttackKind.Melee
                ? WeaponRules.MeleeHit(attacker.Melee, attacker.Dexterity, defender.Evasion, defender.Dexterity, range.Accuracy) * attacker.MeleeAccuracy
                : WeaponRules.RangedHit(attacker.Shooting, attacker.Dexterity, range.Accuracy, u.Mode, attacker.Health, context.Light, context.Weather, attacker.Suppression) * attacker.RangedAccuracy;
            chance = Math.Clamp(chance, .05, .95);
            var kind = WeaponOutcomeKind.Hit;
            if (WeaponRules.Roll(ref u.Random) < WeaponRules.Misfire(spec.Gunpowder, weapon.Condition, spec.MaximumMisfireChance)) kind = WeaponOutcomeKind.Misfire;
            else if (WeaponRules.Roll(ref u.Random) > chance) kind = WeaponOutcomeKind.Miss;
            else if (verb.Kind != WeaponAttackKind.Melee && WeaponRules.Roll(ref u.Random) < context.CoverBlock) kind = WeaponOutcomeKind.Covered;
            else if (WeaponRules.Roll(ref u.Random) < WeaponRules.Evasion(defender.Evasion, defender.Walking, verb.Tracking, defender.Suppression, defender.Down)) kind = WeaponOutcomeKind.Evaded;
            double damage = 0, penetration = 0;
            if (kind == WeaponOutcomeKind.Hit)
            {
                damage = power == 0 ? 0 : WeaponRules.Damage(verb, attacker.Shooting, attacker.Dexterity, attacker.Melee, attacker.Strength, range.Damage,
                    WeaponRules.Quality(u.Quality), spec.Material.Damage * spec.GrowthBaseMultiplier * power, attacker.Health, verb.Kind == WeaponAttackKind.Melee ? attacker.MeleePower : 1);
                if (spec.ManaCost > 0) damage *= attacker.ArcanePower;
                damage *= ammunition?.DamageAt(band, defender.Construct) ?? 1;
                if ((spec.Traits & WeaponTraits.RepeatingBurst) != 0 && u.Mode == WeaponFireMode.Rapid) damage *= 1 + Math.Max(0, rounds - 1) * tuning.AdditionalRoundDamage;
                if ((spec.Traits & WeaponTraits.ShotgunSuppression) != 0) damage *= tuning.ShotgunDamage.At(band);
                damage *= 1 - Math.Clamp(defender.Toughness * .0125, 0, .2);
                penetration = verb.Penetration * WeaponRules.Quality(u.Quality) * spec.Material.Penetration * spec.GrowthBaseMultiplier * power * (ammunition?.Penetration ?? 1);
            }
            var harm = new WeaponDamage(damage, penetration, verb.DamageKind, ammunition?.Nonlethal ?? false, (spec.Traits & WeaponTraits.ArmorBreaker) != 0 ? tuning.ArmorWearMultiplier : 1);
            if (support) harm = default;
            if(!support && kind==WeaponOutcomeKind.Hit && verb.Kind!=WeaponAttackKind.Melee && verb.PhysicalProjectile && world is IWeaponProjectileDefense guard && guard.TryBlockProjectile(context,harm))kind=WeaponOutcomeKind.Blocked;
            if (verb.Kind == WeaponAttackKind.RecoverableThrow && !world.TryDropWeapon(context.Attacker, weapon.Instance, context.Site, context.ToX, context.ToY)) throw new InvalidOperationException("Cannot preserve a thrown physical weapon.");
            if (!support && kind == WeaponOutcomeKind.Hit && !(targeting != null
                ? targeting.TryStrike(context, u.Random, harm)
                : world.TryApplyWeaponDamage(context.Defender, u.Random, harm))) throw new InvalidOperationException("Cannot apply weapon strike to its original body.");
            double suppression = kind == WeaponOutcomeKind.Misfire ? 0 : WeaponRules.Suppression(verb, u.Mode, kind == WeaponOutcomeKind.Hit) * (ammunition?.Suppression ?? 1);
            if ((spec.Traits & WeaponTraits.ShotgunSuppression) != 0) suppression *= tuning.SuppressionMultiplier;
            if (!support && defender.HasBody && kind != WeaponOutcomeKind.Misfire) world.ApplyWeaponStatus(context,
                kind == WeaponOutcomeKind.Hit ? ammunition?.Effects ?? AmmunitionEffects.None : (ammunition?.Effects ?? AmmunitionEffects.None) & (AmmunitionEffects.SmokeScreen | AmmunitionEffects.SignalSupport),
                ammunition?.Potency ?? 0, ammunition?.Duration ?? 0, suppression,
                kind == WeaponOutcomeKind.Hit && ammunition != null ? new WeaponGasExposure(ammunition.AirborneGas, ammunition.AirborneExposure) : default);
            if (!support && defender.HasBody && kind == WeaponOutcomeKind.Hit && (spec.Traits & WeaponTraits.PullOnHit) != 0) world.PullTarget(context.Defender, context);
            var discharge = new WeaponGasExposure(spec.DischargeGas, spec.SmokeExposure);
            var ammunitionDischarge = ammunition != null && (ammunition.Effects & AmmunitionEffects.SmokeScreen) != 0
                ? new WeaponGasExposure(ammunition.AirborneGas, ammunition.AirborneExposure) : default;
            if (kind != WeaponOutcomeKind.Misfire)
                practice?.CreditAttack(context.Attacker, verb.Kind, interval / attacker.AttackSpeed);
            Publish(u, kind, context, harm, verb.ProjectileSpeed, discharge, kind.ToString(), ammunitionDischarge, support ? null : spec.ImpactTag, support ? null : ammunition?.ImpactTag);
        }
        private void Unavailable(Use u, string reason)
        { if (u.LastFailure == reason) return; u.LastFailure = reason; Publish(u, WeaponOutcomeKind.Unavailable, u.LastEngagement, default, 0, default, reason); }
        private void Publish(Use u, WeaponOutcomeKind kind, WeaponEngagement context, WeaponDamage damage, double speed, WeaponGasExposure discharge, string reason, WeaponGasExposure ammunitionDischarge = default, string impactTag = null, string ammunitionImpactTag = null)
        {
            var value = new WeaponOutcome(++sequence, context, u.Instance, kind, damage, speed, discharge, ammunitionDischarge, reason, u.Actor, impactTag, ammunitionImpactTag);
            if (outcomes.Count == 256) outcomes.Dequeue(); outcomes.Enqueue(value); world?.PublishWeaponOutcome(value);
        }
        internal void CollectOutcomes(long after, List<WeaponOutcome> output)
        { output.Clear(); if (after >= sequence) return; foreach (var value in outcomes) if (value.Sequence > after) output.Add(value); }
        public bool TrySelectWeaponMode(string actor, WeaponFireMode mode, int verb, out string reason)
        {
            var w = worn(actor); if (!canCommand(actor) || w.Spec == null || !w.Spec.Supports(mode) || verb < 0 || verb >= w.Spec.Verbs.Count) return Fail("지원하지 않는 공격 방식입니다.", out reason);
            var u = State(actor, w); CancelReload(u, true); u.Mode = mode; u.Verb = verb; u.Engaged = false; u.Cooldown = 0; u.HasStarted=false; reason = null; return true;
        }
        public bool TrySelectAmmunition(string actor, string item, out string reason)
        {
            var w = worn(actor); if (!canCommand(actor) || w.Spec == null) return Fail("무기를 선택할 수 없습니다.", out reason);
            var u = State(actor, w); if (u.Loaded > 0) return Fail("먼저 탄창의 탄약을 꺼내야 합니다.", out reason);
            bool supported = false; foreach (var ammo in w.Spec.Ammunition) if (ammo.Item == item) supported = true;
            if (!supported) return Fail("호환되지 않는 탄약입니다.", out reason);
            CancelReload(u, true); u.Ammunition = item; reason = null; return true;
        }
        public bool TryReloadWeapon(string actor, out string reason)
        {
            var w = worn(actor); if (!canCommand(actor) || world == null || w.Spec == null) return Fail("지금 장전할 수 없습니다.", out reason);
            return BeginReload(State(actor, w), w.Spec, out reason);
        }
        public bool TryCancelWeaponReload(string actor, out string reason)
        {
            var w = worn(actor); if (!canCommand(actor) || w.Spec == null || !uses.TryGetValue(w.Instance, out var u) || u.Reload == null) return Fail("진행 중인 장전이 없습니다.", out reason);
            CancelReload(u, true); reason = null; return true;
        }
        public bool TryUnloadWeapon(string actor, out string reason)
        {
            var w = worn(actor); if (!canCommand(actor) || world == null || w.Spec == null) return Fail("지금 탄약을 꺼낼 수 없습니다.", out reason);
            var u = State(actor, w); if (u.Loaded == 0 || u.Reload != null || !world.TryReturnAmmunition(actor, u.Ammunition, u.Loaded)) return Fail("탄약을 되돌릴 소지 공간이 부족하거나 장전 중입니다.", out reason);
            u.Loaded = 0; u.Ammunition = null; reason = null; return true;
        }
        private static string ReloadOwner(string instance) => "weapon-reload:" + instance;
        private static bool Fail(string message, out string reason) { reason = message; return false; }
        internal SavedWeaponUse[] Capture()
        {
            var rows = new List<SavedWeaponUse>();
            foreach (var u in uses.Values) rows.Add(new SavedWeaponUse { instance = u.Instance, actor = u.Actor, quality = (int)u.Quality,
                mode = (int)u.Mode, verb = u.Verb, ammunition = u.Ammunition, loaded = u.Loaded, reloadItem = u.Reload?.Item, reserved = u.Reload?.Units ?? 0,
                reloadRemaining = u.ReloadRemaining, cooldown = u.Cooldown, power = u.Power, random = u.Random,hasStarted=u.HasStarted });
            return rows.ToArray();
        }
        internal void Restore(SavedWeaponUse[] rows, long savedSequence)
        {
            if (savedSequence < 0 || uses.Count != 0) throw new ArgumentException("Invalid weapon checkpoint.");
            var staged = new Dictionary<string, Use>(StringComparer.Ordinal);
            foreach (var r in rows ?? Array.Empty<SavedWeaponUse>())
            {
                if (r == null || !items.TryRead(r.instance, out _) || definition(r.instance) is not WeaponSpec spec || string.IsNullOrWhiteSpace(r.actor) || !Enum.IsDefined(typeof(WeaponQuality), r.quality) ||
                    !spec.Supports((WeaponFireMode)r.mode) || r.verb < 0 || r.verb >= spec.Verbs.Count || r.loaded < 0 || r.reserved < 0 || r.loaded + r.reserved > spec.MagazineCapacity ||
                    !Valid(r.reloadRemaining, false) || !Valid(r.cooldown, false) || !r.hasStarted && r.cooldown>0 || !Valid(r.power, false) || r.power > 100) throw new ArgumentException("Invalid saved weapon state.");

                string ammo = string.IsNullOrEmpty(r.ammunition) ? null : r.ammunition;
                bool compatible = ammo == null; foreach (var a in spec.Ammunition) if (a.Item == ammo) compatible = true;
                bool reloadCompatible = r.reserved == 0; foreach (var a in spec.Ammunition) if (a.Item == r.reloadItem) reloadCompatible = true;
                if (!reloadCompatible || r.loaded > 0 && r.reserved > 0 && ammo != r.reloadItem || !compatible || r.loaded > 0 && ammo == null || r.reserved == 0 && (r.reloadRemaining != 0 || !string.IsNullOrEmpty(r.reloadItem))) throw new ArgumentException("Invalid saved magazine.");
                var u = new Use { Instance = r.instance, Actor = r.actor, Quality = (WeaponQuality)r.quality, Mode = (WeaponFireMode)r.mode, Verb = r.verb,
                    Ammunition = ammo, Loaded = r.loaded, ReloadRemaining = r.reloadRemaining, Cooldown = r.cooldown, Power = r.power,
                    Random = r.random,HasStarted=r.hasStarted };
                if (!staged.TryAdd(r.instance, u)) throw new ArgumentException("Duplicate saved weapon.");
            }
            var held = new List<IWeaponAmmoClaim>();
            try
            {
                foreach (var r in rows ?? Array.Empty<SavedWeaponUse>()) if (r.reserved > 0)
                {
                    if (world == null || !world.TryResumeAmmunition(r.actor, ReloadOwner(r.instance), r.reloadItem, r.reserved, out var claim)) throw new ArgumentException("Cannot restore a reserved magazine reload.");
                    staged[r.instance].Reload = claim; held.Add(claim);
                }
            }
            catch { foreach (var claim in held) if (!claim.Release()) throw new InvalidOperationException("Cannot roll back a restored magazine claim."); throw; }
            foreach (var pair in staged) uses.Add(pair.Key, pair.Value); sequence = savedSequence;
        }
        private static bool Valid(double value, bool positive) => double.IsFinite(value) && (positive ? value > 0 : value >= 0);
        internal long Sequence => sequence;
    }
}
