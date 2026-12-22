using System;

namespace DungeonStory.World.Combat
{
    public readonly struct CombatantStats
    {
        public bool Down { get; }
        public double AttackSpeed { get; }
        public bool CanAct { get; }
        public bool Construct { get; }
        public bool HasBody { get; }
        public double Melee { get; }
        public double Shooting { get; }
        public double Dexterity { get; }
        public double Strength { get; }
        public double Evasion { get; }
        public double Walking { get; }
        public double Toughness { get; }
        public double Health { get; }
        public double Suppression { get; }
        public double MeleePower { get; }
        public double MeleeAccuracy { get; }
        public double RangedAccuracy { get; }
        public double ArcanePower { get; }
        public CombatantStats(bool down, double health = 1, double walking = 1, double suppression = 0,
            double meleePower = 1, double meleeAccuracy = 1, double rangedAccuracy = 1, double arcanePower = 1,
            double melee = 0, double shooting = 0, double dexterity = 0, double strength = 0, double evasion = 0, double toughness = 0, bool construct = false, double attackSpeed = 1, bool canAct = true, bool hasBody = true)
        {
            if (!WeaponRules.Nonnegative(health) || !WeaponRules.Nonnegative(walking) || !WeaponRules.Nonnegative(suppression) ||
                !WeaponRules.Nonnegative(meleePower) || !WeaponRules.Nonnegative(meleeAccuracy) || !WeaponRules.Nonnegative(rangedAccuracy) ||
                !WeaponRules.Nonnegative(arcanePower) || !WeaponRules.Nonnegative(melee) || !WeaponRules.Nonnegative(shooting) ||
                !WeaponRules.Nonnegative(dexterity) || !WeaponRules.Nonnegative(strength) || !WeaponRules.Nonnegative(evasion) || !WeaponRules.Nonnegative(toughness)) throw new ArgumentException("Invalid combatant state.");
            Down = down; Health = health; Walking = walking; Suppression = suppression; MeleePower = meleePower; MeleeAccuracy = meleeAccuracy;
            RangedAccuracy = rangedAccuracy; ArcanePower = arcanePower; Melee = melee; Shooting = shooting; Dexterity = dexterity; Strength = strength; Evasion = evasion; Toughness = toughness; Construct = construct;
            if (!WeaponRules.Nonnegative(attackSpeed)) throw new ArgumentException("Invalid attack speed.");
            AttackSpeed = attackSpeed;
            CanAct = canAct;HasBody=hasBody;
        }
    }
    public readonly struct WeaponEngagement
    {
        public string Attacker { get; }
        public string Defender { get; }
        public string Site { get; }
        public int FromX { get; }
        public int FromY { get; }
        public int ToX { get; }
        public int ToY { get; }
        public double Distance { get; }
        public bool HasLineOfSight { get; }
        public double CoverBlock { get; }
        public double Light { get; }
        public double Weather { get; }
        public bool FriendlyFireRisk { get; }
        public bool ForceFire { get; }
        public WeaponEngagement(string attacker, string defender, string site, int fromX, int fromY, int toX, int toY,
            bool lineOfSight, double coverBlock = 0, double light = 1, double weather = 1, bool friendlyFireRisk = false, bool forceFire = false)
        {
            if (string.IsNullOrWhiteSpace(attacker) || string.IsNullOrWhiteSpace(defender) || attacker == defender || string.IsNullOrWhiteSpace(site) || !WeaponRules.Unit(coverBlock) || !WeaponRules.Unit(light) || !WeaponRules.Unit(weather)) throw new ArgumentException("Invalid weapon engagement.");
            Attacker = attacker; Defender = defender; Site = site; FromX = fromX; FromY = fromY; ToX = toX; ToY = toY;
            double dx = (double)fromX - toX, dy = (double)fromY - toY; Distance = Math.Sqrt(dx * dx + dy * dy);
            HasLineOfSight = lineOfSight; CoverBlock = coverBlock; Light = light; Weather = weather; FriendlyFireRisk = friendlyFireRisk; ForceFire = forceFire;
        }
    }
    public readonly struct WeaponDamage
    {
        public double ArmorWear { get; }
        public double Amount { get; }
        public double Penetration { get; }
        public WeaponDamageKind Kind { get; }
        public bool Nonlethal { get; }
        public WeaponDamage(double amount, double penetration, WeaponDamageKind kind, bool nonlethal, double armorWear = 1)
        { if (!WeaponRules.Nonnegative(amount) || !WeaponRules.Nonnegative(penetration) || !WeaponRules.Nonnegative(armorWear) || !Enum.IsDefined(typeof(WeaponDamageKind), kind)) throw new ArgumentException("Invalid weapon harm."); Amount = amount; Penetration = penetration; Kind = kind; Nonlethal = nonlethal; ArmorWear = armorWear; }
    }
    public enum WeaponOutcomeKind { Hit, Miss, Evaded, Covered, Misfire, ReloadStarted, Reloaded, ReloadCancelled, Unavailable, Blocked }
    public readonly struct WeaponGasExposure
    {
        public string Channel { get; }
        public double Amount { get; }
        public WeaponGasExposure(string channel, double amount)
        {
            if (!WeaponRules.Nonnegative(amount) || amount > 0 && string.IsNullOrWhiteSpace(channel))
                throw new ArgumentException("A positive weapon gas exposure needs a channel.");
            Channel = channel; Amount = amount;
        }
    }
    public readonly struct WeaponOutcome
    {
        public string ImpactTag { get; }
        public string AmmunitionImpactTag { get; }
        public long Sequence { get; }
        public WeaponEngagement Engagement { get; }
        public string Instance { get; }
        public WeaponOutcomeKind Kind { get; }
        public WeaponDamage Damage { get; }
        public double ProjectileSpeed { get; }
        public WeaponGasExposure Discharge { get; }
        public WeaponGasExposure AmmunitionDischarge { get; }
        public string Reason { get; }
        public string Actor { get; }
        public WeaponOutcome(long sequence, WeaponEngagement engagement, string instance, WeaponOutcomeKind kind, WeaponDamage damage, double speed,
            WeaponGasExposure discharge, WeaponGasExposure ammunitionDischarge, string reason, string actor = null, string impactTag = null, string ammunitionImpactTag = null)
        { Sequence = sequence; Engagement = engagement; Instance = instance; Kind = kind; Damage = damage; ProjectileSpeed = speed; Discharge = discharge; AmmunitionDischarge = ammunitionDischarge; Reason = reason; Actor = actor ?? engagement.Attacker; ImpactTag = impactTag; AmmunitionImpactTag = ammunitionImpactTag; }
    }
    public interface IWeaponAmmoClaim
    {
        string Item { get; }
        int Units { get; }
        bool Consume();
        bool Release();
    }
    // Timing queries never grant practice. Report one completed attack, even for a burst.
    public interface IAttackPractice
    {
        double AttackInterval(string actor, WeaponAttackKind kind, double seconds);
        void CreditAttack(string actor, WeaponAttackKind kind, double interval);
    }

    // Implemented at composition: each operation goes to the existing state owner.
    public interface IWeaponWorld
    {
        bool TryReadCombatant(string actor, out CombatantStats stats);
        bool TrySpendMana(string actor, double amount);
        bool TryApplyWeaponDamage(string target, uint seed, WeaponDamage damage);
        void ApplyWeaponStatus(WeaponEngagement engagement, AmmunitionEffects effects, double potency, double duration, double suppression, WeaponGasExposure airborne);
        bool TryReserveAmmunition(string actor, string owner, string item, int maximum, out IWeaponAmmoClaim claim);
        bool TryResumeAmmunition(string actor, string owner, string item, int units, out IWeaponAmmoClaim claim);
        bool TryReturnAmmunition(string actor, string item, int units);
        bool TryDropWeapon(string actor, string instance, string site, int x, int y);
        void PullTarget(string target, WeaponEngagement engagement);
        void PublishWeaponOutcome(WeaponOutcome outcome);
    }
    public readonly struct WeaponUseView
    {
        public string Instance { get; }
        public WeaponSpec Definition { get; }
        public WeaponQuality Quality { get; }
        public WeaponMaterialSpec Material { get; }
        public WeaponFireMode Mode { get; }
        public int Verb { get; }
        public string Ammunition { get; }
        public int Loaded { get; }
        public int Reserved { get; }
        public double ReloadRemaining { get; }
        public double Condition { get; }
        public double Power { get; }
        public WeaponUseView(string instance, WeaponSpec definition, WeaponQuality quality, WeaponMaterialSpec material, WeaponFireMode mode,
            int verb, string ammunition, int loaded, int reserved, double reloadRemaining, double condition, double power)
        { Instance = instance; Definition = definition; Quality = quality; Material = material; Mode = mode; Verb = verb; Ammunition = ammunition; Loaded = loaded; Reserved = reserved; ReloadRemaining = reloadRemaining; Condition = condition; Power = power; }
    }
    public interface ICharacterWeaponUse
    {
        bool TryReadWeapon(string actor, out WeaponUseView weapon);
        bool TryReadEngagementWeapon(string actor, double distance, out WeaponSpec definition)
        {
            definition=null;
            if(!double.IsFinite(distance) || distance<0 || !TryReadWeapon(actor,out var weapon))return false;
            definition=weapon.Definition;return definition!=null;
        }
        void AdvanceWeapon(WeaponEngagement engagement, double seconds);
        void InterruptWeapon(string actor);
    }
    public interface IWeaponCommands
    {
        bool TrySelectWeaponMode(string actor, WeaponFireMode mode, int verb, out string reason);
        bool TrySelectAmmunition(string actor, string item, out string reason);
        bool TryReloadWeapon(string actor, out string reason);
        bool TryCancelWeaponReload(string actor, out string reason);
        bool TryUnloadWeapon(string actor, out string reason);
    }
}
