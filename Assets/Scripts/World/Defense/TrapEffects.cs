using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Industry
{
    public interface ICombatTrapEffects
    {
        bool CanPublishCombat(string tag, string actor, double amount, double directionX, double directionY, out string reason);
        bool TryPublishCombat(string tag, string actor, double amount, double directionX, double directionY);
    }
    public interface IBoundaryTrapEffects
    {
        bool CanOpenBoundary(BoundaryCoord edge, bool open, out string reason);
        bool TryOpenBoundary(BoundaryCoord edge, bool open);
    }
    public interface IDefenseEffects
    {
        bool CanApply(TrapEffectPreview effect, string characterId, CellCoord cell, out string reason);
        bool TryImpact(string characterId, WeaponVerb attack, double damage, double penetration);
        bool TryHeat(CellCoord cell, double amount);
        bool TryIgnite(CellCoord cell, double dose);
        bool TryChannel(CellCoord cell, string channel, double amount);
        bool TryStatus(string characterId, AmmunitionEffects status, double potency, double duration);
    }

    public readonly struct TrapEffectPreview
    {
        public TrapEffectDefinition Definition { get; }
        public WeaponVerb? ImpactAttack { get; }
        public AmmunitionEffects StatusEffects { get; }
        public double Amount { get; }
        public bool Ignites { get; }
        public double Penetration { get; }
        public double Duration { get; }
        public string Relation { get; }
        public double DirectionX { get; }
        public double DirectionY { get; }
        internal TrapEffectPreview(TrapEffectDefinition definition, double amount, double penetration = 0, double duration = 0, string relation = null, WeaponVerb? impactAttack = null, AmmunitionEffects statusEffects = AmmunitionEffects.None, bool ignites = false, double directionX=0,double directionY=0)
        { Definition = definition; Amount = amount; Penetration = penetration; Duration = duration; Relation = relation; ImpactAttack = impactAttack; StatusEffects = statusEffects; Ignites = ignites; DirectionX=directionX;DirectionY=directionY; }
        internal TrapEffectPreview Rotated(int rotation)
        {
            var (x,y)=(rotation&3) switch {1=>(-DirectionY,DirectionX),2=>(-DirectionX,-DirectionY),3=>(DirectionY,-DirectionX),_=>(DirectionX,DirectionY)};
            return new TrapEffectPreview(Definition,Amount,Penetration,Duration,Relation,ImpactAttack,StatusEffects,Ignites,x,y);
        }
    }

    public abstract class TrapEffectDefinition
    {
        public abstract bool TargetsActor { get; }
        public virtual bool RequiresRearm=>false;
        public virtual CellCoord ResolveCell(CellCoord origin,CellCoord impact)=>impact;
        public virtual CellCoord ObservedCell(CellCoord origin,CellCoord impact)=>ResolveCell(origin,impact);
        public virtual bool CanRearm(IDefenseEffects sink,CellCoord origin,out string reason){reason=null;return true;}
        public virtual bool Rearm(IDefenseEffects sink,CellCoord origin)=>true;
        public double OutputCostPerUnit { get; }
        protected TrapEffectDefinition(double outputCostPerUnit)
        { TrapDefinitionRules.RequirePositive(outputCostPerUnit, nameof(outputCostPerUnit)); OutputCostPerUnit = outputCostPerUnit; }
        public abstract TrapEffectPreview Preview(int units, WeaponMaterialSpec material);
        public abstract bool Apply(IDefenseEffects sink, string characterId, CellCoord cell, TrapEffectPreview preview);
        public virtual bool CanApply(IDefenseEffects sink, string actor, CellCoord cell, TrapEffectPreview preview, out string reason) => sink.CanApply(preview, actor, cell, out reason);
        public static TrapEffectDefinition CombatEvent(string tag, double amount, double cost = 1, double directionX = 0, double directionY = 0) => new CombatEventEffect(tag, amount, cost, directionX, directionY);
        public static TrapEffectDefinition Boundary(BoundaryAxis axis, int offsetX, int offsetY, bool open, double cost = 1, bool restoreOnRearm = false) => new BoundaryEffect(axis, offsetX, offsetY, open, cost, restoreOnRearm);
        public static TrapEffectDefinition Impact(WeaponVerb verb, double outputCostPerUnit = 1) => new Physical(verb, outputCostPerUnit);
        public static TrapEffectDefinition Ignition(double dose, double outputCostPerUnit = 1) => new Igniting(dose, outputCostPerUnit);
        public static TrapEffectDefinition Heat(double amount, double outputCostPerUnit = 1) => new Thermal(amount, outputCostPerUnit);
        public static TrapEffectDefinition Channel(string channel, double amount, double outputCostPerUnit = 1) => new Emission(channel, amount, outputCostPerUnit);
        public static TrapEffectDefinition Status(AmmunitionEffects status, double potency, double duration, double outputCostPerUnit = 1) => new Condition(status, potency, duration, outputCostPerUnit);
        protected static void ValidateUnits(int units) { if (units <= 0) throw new ArgumentOutOfRangeException(nameof(units)); }
        protected void ValidatePreview(TrapEffectPreview preview)
        { if (!ReferenceEquals(preview.Definition, this)) throw new ArgumentException("Effect preview belongs to a different definition."); }

        private sealed class CombatEventEffect : TrapEffectDefinition
        {
            private readonly string tag; private readonly double amount, directionX, directionY;
            public override bool TargetsActor => true;
            internal CombatEventEffect(string tag, double amount, double cost, double directionX, double directionY) : base(cost)
            {
                TrapDefinitionRules.RequireId(tag); TrapDefinitionRules.RequirePositive(amount, nameof(amount));
                if (!double.IsFinite(directionX) || !double.IsFinite(directionY)) throw new ArgumentException("Invalid trap direction.");
                this.tag = tag; this.amount = amount; this.directionX = directionX; this.directionY = directionY;
            }
            public override TrapEffectPreview Preview(int units, WeaponMaterialSpec material)
            { ValidateUnits(units); return new TrapEffectPreview(this, amount * units, relation: tag,directionX:directionX,directionY:directionY); }
            public override bool CanApply(IDefenseEffects sink, string actor, CellCoord cell, TrapEffectPreview preview, out string reason)
            {
                ValidatePreview(preview);
                if (sink is ICombatTrapEffects combat) return combat.CanPublishCombat(tag, actor, preview.Amount, preview.DirectionX, preview.DirectionY, out reason);
                reason = "전투 반응 실행기가 연결되지 않았습니다."; return false;
            }
            public override bool Apply(IDefenseEffects sink, string actor, CellCoord cell, TrapEffectPreview preview)
            { ValidatePreview(preview); return sink is ICombatTrapEffects combat && combat.TryPublishCombat(tag, actor, preview.Amount, preview.DirectionX, preview.DirectionY); }
        }
        private sealed class BoundaryEffect : TrapEffectDefinition
        {
            private readonly BoundaryAxis axis; private readonly int x, y; private readonly bool open,restoreOnRearm;
            public override bool TargetsActor => false;
            internal BoundaryEffect(BoundaryAxis axis, int x, int y, bool open, double cost,bool restoreOnRearm) : base(cost)
            { if (!Enum.IsDefined(typeof(BoundaryAxis), axis)) throw new ArgumentException("Invalid boundary axis."); this.axis = axis; this.x = x; this.y = y; this.open = open;this.restoreOnRearm=restoreOnRearm; }
            private BoundaryCoord At(CellCoord cell) => new(checked(cell.X + x), checked(cell.Y + y), axis);
            public override bool RequiresRearm=>restoreOnRearm;
            public override CellCoord ResolveCell(CellCoord origin,CellCoord impact)=>origin;
            public override CellCoord ObservedCell(CellCoord origin,CellCoord impact)=>new(At(origin).X,At(origin).Y);
            public override bool CanRearm(IDefenseEffects sink,CellCoord origin,out string reason)
            {
                reason=null;if(!restoreOnRearm)return true;
                if(sink is IBoundaryTrapEffects boundaries)return boundaries.CanOpenBoundary(At(origin),!open,out reason);
                reason="경계 재무장 실행기가 연결되지 않았습니다.";return false;
            }
            public override bool Rearm(IDefenseEffects sink,CellCoord origin)=>!restoreOnRearm||sink is IBoundaryTrapEffects boundaries&&boundaries.TryOpenBoundary(At(origin),!open);

            public override TrapEffectPreview Preview(int units, WeaponMaterialSpec material)
            { ValidateUnits(units); if (units != 1) throw new ArgumentException("A boundary actuator has one output."); return new TrapEffectPreview(this, 1); }
            public override bool CanApply(IDefenseEffects sink, string actor, CellCoord cell, TrapEffectPreview preview, out string reason)
            {
                ValidatePreview(preview);
                if (sink is IBoundaryTrapEffects boundaries) return boundaries.CanOpenBoundary(At(cell), open, out reason);
                reason = "경계 개폐 실행기가 연결되지 않았습니다."; return false;
            }
            public override bool Apply(IDefenseEffects sink, string actor, CellCoord cell, TrapEffectPreview preview)
            { ValidatePreview(preview); return sink is IBoundaryTrapEffects boundaries && boundaries.TryOpenBoundary(At(cell), open); }
        }

        private sealed class Physical : TrapEffectDefinition
        {
            private readonly WeaponVerb verb;
            public override bool TargetsActor => true;
            internal Physical(WeaponVerb verb, double outputCostPerUnit) : base(outputCostPerUnit)
            { if (verb.Seconds <= 0) throw new ArgumentException("Missing physical attack."); this.verb = verb; }
            public override TrapEffectPreview Preview(int units, WeaponMaterialSpec material)
            {
                ValidateUnits(units);
                return new TrapEffectPreview(this, WeaponRules.Damage(verb, 0, 0, 0, 0, 1, 1, material?.Damage ?? 1, 1, 1) * units,
                    verb.Penetration * (material?.Penetration ?? 1), impactAttack: verb);
            }
            public override bool Apply(IDefenseEffects sink, string characterId, CellCoord cell, TrapEffectPreview preview)
            { ValidatePreview(preview); return sink.TryImpact(characterId, verb, preview.Amount, preview.Penetration); }
        }
        private sealed class Igniting : TrapEffectDefinition
        {
            private readonly double dose;
            public override bool TargetsActor => false;
            internal Igniting(double dose, double outputCostPerUnit) : base(outputCostPerUnit)
            { TrapDefinitionRules.RequirePositive(dose, nameof(dose)); this.dose = dose; }
            public override TrapEffectPreview Preview(int units, WeaponMaterialSpec material)
            { ValidateUnits(units); return new TrapEffectPreview(this, dose * units, ignites: true); }
            public override bool Apply(IDefenseEffects sink, string characterId, CellCoord cell, TrapEffectPreview preview)
            { ValidatePreview(preview); return sink.TryIgnite(cell, preview.Amount); }
        }
        private sealed class Thermal : TrapEffectDefinition
        {
            private readonly double amount;
            public override bool TargetsActor => false;
            internal Thermal(double amount, double outputCostPerUnit) : base(outputCostPerUnit) { TrapDefinitionRules.RequirePositive(amount, nameof(amount)); this.amount = amount; }
            public override TrapEffectPreview Preview(int units, WeaponMaterialSpec material)
            { ValidateUnits(units); return new TrapEffectPreview(this, amount * units, relation: DungeonStory.World.Environment.EnvironmentChannels.Temperature); }
            public override bool Apply(IDefenseEffects sink, string characterId, CellCoord cell, TrapEffectPreview preview)
            { ValidatePreview(preview); return sink.TryHeat(cell, preview.Amount); }
        }
        private sealed class Emission : TrapEffectDefinition
        {
            private readonly string channel; private readonly double amount;
            public override bool TargetsActor => false;
            internal Emission(string channel, double amount, double outputCostPerUnit) : base(outputCostPerUnit)
            { TrapDefinitionRules.RequireId(channel); TrapDefinitionRules.RequirePositive(amount, nameof(amount)); this.channel = channel; this.amount = amount; }
            public override TrapEffectPreview Preview(int units, WeaponMaterialSpec material)
            { ValidateUnits(units); return new TrapEffectPreview(this, amount * units, relation: channel); }
            public override bool Apply(IDefenseEffects sink, string characterId, CellCoord cell, TrapEffectPreview preview)
            { ValidatePreview(preview); return sink.TryChannel(cell, channel, preview.Amount); }
        }
        private sealed class Condition : TrapEffectDefinition
        {
            private readonly AmmunitionEffects status; private readonly double potency, duration;
            public override bool TargetsActor => true;
            internal Condition(AmmunitionEffects status, double potency, double duration, double outputCostPerUnit) : base(outputCostPerUnit)
            { if (status == AmmunitionEffects.None || (status & ~(AmmunitionEffects.Tranquilized | AmmunitionEffects.ManaBlocked | AmmunitionEffects.Burning)) != 0) throw new ArgumentException("Unsupported direct-target trap status."); TrapDefinitionRules.RequirePositive(potency, nameof(potency)); TrapDefinitionRules.RequirePositive(duration, nameof(duration)); this.status = status; this.potency = potency; this.duration = duration; }
            public override TrapEffectPreview Preview(int units, WeaponMaterialSpec material)
            { ValidateUnits(units); return new TrapEffectPreview(this, potency * units, duration: duration, statusEffects: status); }
            public override bool Apply(IDefenseEffects sink, string characterId, CellCoord cell, TrapEffectPreview preview)
            { ValidatePreview(preview); return sink.TryStatus(characterId, status, preview.Amount, preview.Duration); }
        }
    }
}
