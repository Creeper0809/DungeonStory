using System;
using System.Collections.Generic;

namespace DungeonStory.World.Combat
{
    public enum CombatEventKind { Impact, StatusApplied, Moved, Landed, Interval, Expired }
    public readonly struct CombatEvent
    {
        public CombatEventKind Kind { get; }
        public string Tag { get; }
        public string Source { get; }
        public string Target { get; }
        public string Origin { get; }
        public double Value { get; }
        public double DirectionX { get; }
        public double DirectionY { get; }
        public CombatEvent(CombatEventKind kind, string tag, string source, string target, double value = 0,
            double directionX = 0, double directionY = 0)
            : this(kind, tag, source, target, target, value, directionX, directionY) { }
        private CombatEvent(CombatEventKind kind, string tag, string source, string target, string origin,
            double value, double directionX, double directionY)
        {
            if (!Enum.IsDefined(typeof(CombatEventKind), kind) || !CombatDefinitionRules.Nonnegative(value) ||
                !double.IsFinite(directionX) || !double.IsFinite(directionY)) throw new ArgumentException("Invalid combat event.");
            CombatDefinitionRules.Key(target);
            CombatDefinitionRules.Key(origin);
            Kind = kind; Tag = tag; Source = source; Target = target; Origin = origin; Value = value;
            DirectionX = directionX; DirectionY = directionY;
        }
        public CombatEvent ForTarget(string target) => new(Kind, Tag, Source, target, Origin, Value, DirectionX, DirectionY);
    }

    public readonly struct CombatStatusCost
    {
        public string Status { get; }
        public double Amount { get; }
        public bool ConsumeAll { get; }
        public CombatStatusCost(string status, double amount, bool consumeAll = false)
        {
            CombatDefinitionRules.Key(status);
            if (!CombatDefinitionRules.Positive(amount)) throw new ArgumentException("Invalid status consumption.");
            Status = status; Amount = amount; ConsumeAll = consumeAll;
        }
    }

    public readonly struct CombatEnvironmentCost
    {
        public string Channel { get; }
        public float Amount { get; }
        public CombatEnvironmentCost(string channel, float amount)
        {
            CombatDefinitionRules.Key(channel);
            if (!float.IsFinite(amount) || amount <= 0) throw new ArgumentException("Invalid environment consumption.");
            Channel = channel; Amount = amount;
        }
    }

    /// <summary>Distinguishes exhausted tissue from a rejected damage command after earlier outputs.</summary>
    public interface ICombatReactionDamageState
    {
        bool IsDamageExhausted(string actor);
    }

    public interface ICombatSurfaceFreezingWorld
    {
        bool CanFreezeSurface(string actor,double maximumWaterUnits);
        bool TryFreezeSurface(string actor,double maximumWaterUnits);
    }

    public interface ICombatRadialDisplacementWorld
    {
        bool TryReadRadialDirection(string originActor, string targetActor, out double x, out double y);
    }

    public interface ICombatExtinguishWorld
    {
        bool TryExtinguishBurn(string actor, double fraction);
    }

    public enum CombatDisplacementMode : byte { Fixed = 0, EventDirection = 1, RadialFromOrigin = 2 }

    public enum CombatReactionVisualCue : byte
    {
        None = 0,
        Explosion = 1,
        ShockChain = 2,
        FrostShatter = 3,
        SteamQuench = 4,
        AcidSplash = 5,
        Shockwave = 6,
    }

    public readonly struct CombatReactionNotice
    {
        public string ReactionId { get; }
        public CombatReactionVisualCue VisualCue { get; }
        public string OriginTarget { get; }
        public double ConsumedAmount { get; }
        public IReadOnlyList<string> AffectedTargets { get; }
        internal CombatReactionNotice(string reactionId, CombatReactionVisualCue visualCue, string originTarget,
            double consumedAmount, IReadOnlyList<string> affectedTargets)
        {
            ReactionId = reactionId;
            VisualCue = visualCue;
            OriginTarget = originTarget;
            ConsumedAmount = consumedAmount;
            AffectedTargets = affectedTargets;
        }
    }
    public interface ICombatReactionWorld
    {
        bool IsAvailable(string actor);
        bool CanAddStatus(string actor, string status, double amount);
        bool CanDamage(string actor, WeaponDamage damage);
        bool CanDisplace(string actor);
        bool CanEmit(string actor, string channel, double amount);
        bool CanControl(string actor, CombatControl control);
        bool CanBleed(string actor);
        bool CanIgnite(string actor, double dose);
        bool TryIgnite(string actor, double dose);
        bool CanBlockMana(string actor);
        bool TryBlockMana(string actor, double seconds);
        bool TryBleed(string actor, double fraction);
        bool TryBurn(string actor, double potency, double seconds);
        bool TryReadEnvironment(string actor, string channel, out double value);
        double ReadStatus(string actor, string status);
        bool TryConsumeInputs(string actor, IReadOnlyList<CombatStatusCost> statuses, IReadOnlyList<CombatEnvironmentCost> environment);
        bool CanCorrodeArmor(string actor);
        bool TryCorrodeArmor(string actor, double fraction);
        bool TryAddStatus(string actor, string status, double amount, string source);
        bool TryDamage(string actor, string source, WeaponDamage damage);
        bool TryDisplace(string actor, string source, double x, double y, double impulse);
        bool TryEmit(string actor, string channel, double amount);
        bool TryControl(string actor, string source, CombatControl control, double seconds);
        void CollectNearby(string origin, string source, double radius, bool hostileOnly, List<string> output);
    }
    public enum CombatControl { Flee }

    public abstract class CombatCondition
    {
        public abstract bool Matches(ICombatReactionWorld world, CombatEvent fact);
        public static CombatCondition Status(string id, double minimum, double maximum = double.MaxValue) => new StatusRange(id, minimum, maximum);
        public static CombatCondition Environment(string channel, double minimum, double maximum) => new EnvironmentRange(channel, minimum, maximum);
        private sealed class EnvironmentRange : CombatCondition
        {
            private readonly string channel; private readonly double minimum, maximum;
            internal EnvironmentRange(string channel, double minimum, double maximum)
            {
                CombatDefinitionRules.Key(channel);
                if (!double.IsFinite(minimum) || !double.IsFinite(maximum) || maximum < minimum) throw new ArgumentException("Invalid environment reaction range.");
                this.channel = channel; this.minimum = minimum; this.maximum = maximum;
            }
            public override bool Matches(ICombatReactionWorld world, CombatEvent fact) =>
                world.TryReadEnvironment(fact.Target, channel, out double value) && value >= minimum && value <= maximum;
        }
        private sealed class StatusRange : CombatCondition
        {
            private readonly string id;
            private readonly double minimum, maximum;
            internal StatusRange(string id, double minimum, double maximum)
            {
                CombatDefinitionRules.Key(id);
                if (!CombatDefinitionRules.Nonnegative(minimum) || !double.IsFinite(maximum) || maximum < minimum)
                    throw new ArgumentException("Invalid status condition.");
                this.id = id; this.minimum = minimum; this.maximum = maximum;
            }
            public override bool Matches(ICombatReactionWorld world, CombatEvent fact)
            { double amount = world.ReadStatus(fact.Target, id); return amount >= minimum && amount <= maximum; }
        }
    }

    public readonly struct CombatEffectAmount
    {
        public double Constant { get; }
        public double EventScale { get; }
        public double ConsumedScale { get; }
        public CombatEffectAmount(double constant, double eventScale = 0, double consumedScale = 0)
        {
            if (!CombatDefinitionRules.Nonnegative(constant) || !CombatDefinitionRules.Nonnegative(eventScale) || !CombatDefinitionRules.Nonnegative(consumedScale))
                throw new ArgumentException("Invalid combat effect magnitude.");
            Constant = constant; EventScale = eventScale; ConsumedScale = consumedScale;
        }
        public double Resolve(CombatEvent fact, double consumed)
        {
            double value = Constant + EventScale * fact.Value + ConsumedScale * consumed;
            if (!CombatDefinitionRules.Nonnegative(value)) throw new OverflowException("Combat effect magnitude overflow.");
            return value;
        }
    }

    public abstract class CombatEffectDefinition
    {
        private readonly CombatEffectAmount? magnitude;
        protected CombatEffectDefinition() { }
        protected CombatEffectDefinition(CombatEffectAmount magnitude) { this.magnitude = magnitude; }
        internal void ValidateMagnitude(CombatEvent fact, double consumed) { magnitude?.Resolve(fact, consumed); }
        internal virtual bool SkipExhaustedDamage(ICombatReactionWorld world, string actor) => false;
        public abstract bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed);
        public abstract bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed);
        public static CombatEffectDefinition AddStatus(string id, CombatEffectAmount amount) => new StatusEffect(id, amount);
        public static CombatEffectDefinition Damage(CombatEffectAmount amount, double penetration, WeaponDamageKind kind, bool nonlethal) => new DamageEffect(amount, penetration, kind, nonlethal);
        public static CombatEffectDefinition Displace(CombatEffectAmount amount, double x, double y, bool eventDirection) =>
            new DisplaceEffect(amount, x, y, eventDirection ? CombatDisplacementMode.EventDirection : CombatDisplacementMode.Fixed);
        public static CombatEffectDefinition Displace(CombatEffectAmount amount, double x, double y, CombatDisplacementMode mode) =>
            new DisplaceEffect(amount, x, y, mode);
        public static CombatEffectDefinition Emit(string channel, CombatEffectAmount amount) => new EmissionEffect(channel, amount);
        public static CombatEffectDefinition Control(CombatControl control, CombatEffectAmount seconds) => new ControlEffect(control, seconds);
        public static CombatEffectDefinition Ignite(CombatEffectAmount dose) => new IgnitionEffect(dose);
        public static CombatEffectDefinition FreezeSurface(CombatEffectAmount maximumWaterUnits)=>new SurfaceFreezingEffect(maximumWaterUnits);
        private sealed class SurfaceFreezingEffect:CombatEffectDefinition
        {
            private readonly CombatEffectAmount units;
            internal SurfaceFreezingEffect(CombatEffectAmount units):base(units)=>this.units=units;
            public override bool CanApply(ICombatReactionWorld world,CombatEvent fact,double consumed)=>
                world is ICombatSurfaceFreezingWorld surface && surface.CanFreezeSurface(fact.Target,units.Resolve(fact,consumed));
            public override bool Apply(ICombatReactionWorld world,CombatEvent fact,double consumed)=>
                world is ICombatSurfaceFreezingWorld surface && surface.TryFreezeSurface(fact.Target,units.Resolve(fact,consumed));
        }
        public static CombatEffectDefinition CorrodeArmor(CombatEffectAmount fraction) => new CorrosionEffect(fraction);
        private sealed class CorrosionEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount fraction;
            internal CorrosionEffect(CombatEffectAmount fraction) : base(fraction) => this.fraction = fraction;
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) =>
                fraction.Resolve(fact, consumed) <= 1 && world.CanCorrodeArmor(fact.Target);
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed) =>
                world.TryCorrodeArmor(fact.Target, fraction.Resolve(fact, consumed));
        }
        private sealed class IgnitionEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount dose;
            internal IgnitionEffect(CombatEffectAmount dose) : base(dose)=>this.dose=dose;
            public override bool CanApply(ICombatReactionWorld world,CombatEvent fact,double consumed)=>world.CanIgnite(fact.Target,dose.Resolve(fact,consumed));
            public override bool Apply(ICombatReactionWorld world,CombatEvent fact,double consumed)=>world.TryIgnite(fact.Target,dose.Resolve(fact,consumed));
        }
        public static CombatEffectDefinition BlockMana(CombatEffectAmount seconds) => new ManaBlockEffect(seconds);
        private sealed class ManaBlockEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount seconds;
            internal ManaBlockEffect(CombatEffectAmount seconds) : base(seconds) => this.seconds=seconds;
            public override bool CanApply(ICombatReactionWorld world,CombatEvent fact,double consumed) => world.CanBlockMana(fact.Target);
            public override bool Apply(ICombatReactionWorld world,CombatEvent fact,double consumed) => world.TryBlockMana(fact.Target,seconds.Resolve(fact,consumed));
        }
        public static CombatEffectDefinition Bleed(CombatEffectAmount amount) => new BloodEffect(amount);
        public static CombatEffectDefinition Burn(CombatEffectAmount potency, double seconds) => new BurnEffect(potency, seconds);
        public static CombatEffectDefinition Extinguish(CombatEffectAmount fraction) => new ExtinguishEffect(fraction);
        private sealed class ExtinguishEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount fraction;
            internal ExtinguishEffect(CombatEffectAmount fraction) : base(fraction) => this.fraction = fraction;
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.IsAvailable(fact.Target);
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed)
            {
                double amount = Math.Clamp(fraction.Resolve(fact, consumed), 0, 1);
                if (amount > 0 && world is ICombatExtinguishWorld extinguishable)
                    extinguishable.TryExtinguishBurn(fact.Target, amount);
                return world.IsAvailable(fact.Target);
            }
        }
        private sealed class BloodEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount amount;
            internal BloodEffect(CombatEffectAmount amount) : base(amount) => this.amount = amount;
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.CanBleed(fact.Target);
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.TryBleed(fact.Target, amount.Resolve(fact, consumed));
        }
        private sealed class BurnEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount potency; private readonly double seconds;
            internal BurnEffect(CombatEffectAmount potency, double seconds) : base(potency)
            { if (!CombatDefinitionRules.Positive(seconds)) throw new ArgumentException("Invalid burn duration."); this.potency = potency; this.seconds = seconds; }
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.IsAvailable(fact.Target);
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.TryBurn(fact.Target, potency.Resolve(fact, consumed), seconds);
        }

        private sealed class StatusEffect : CombatEffectDefinition
        {
            private readonly string id; private readonly CombatEffectAmount amount;
            internal StatusEffect(string id, CombatEffectAmount amount) : base(amount) { CombatDefinitionRules.Key(id); this.id = id; this.amount = amount; }
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) => amount.Resolve(fact, consumed) == 0 || world.CanAddStatus(fact.Target, id, amount.Resolve(fact, consumed));
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed) => amount.Resolve(fact, consumed) == 0 || world.TryAddStatus(fact.Target, id, amount.Resolve(fact, consumed), fact.Source);
        }
        private sealed class DamageEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount amount; private readonly double penetration;
            private readonly WeaponDamageKind kind; private readonly bool nonlethal;
            internal override bool SkipExhaustedDamage(ICombatReactionWorld world, string actor) =>
                world is ICombatReactionDamageState state && state.IsDamageExhausted(actor);
            internal DamageEffect(CombatEffectAmount amount, double penetration, WeaponDamageKind kind, bool nonlethal) : base(amount)
            { _ = new WeaponDamage(0, penetration, kind, nonlethal); this.amount = amount; this.penetration = penetration; this.kind = kind; this.nonlethal = nonlethal; }
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.TryDamage(fact.Target, fact.Source, new WeaponDamage(amount.Resolve(fact, consumed), penetration, kind, nonlethal));
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.CanDamage(fact.Target, new WeaponDamage(amount.Resolve(fact, consumed), penetration, kind, nonlethal));
        }
        private sealed class DisplaceEffect : CombatEffectDefinition
        {
            private readonly CombatEffectAmount amount; private readonly double x, y; private readonly CombatDisplacementMode mode;
            internal DisplaceEffect(CombatEffectAmount amount, double x, double y, CombatDisplacementMode mode) : base(amount)
            {
                if (!Enum.IsDefined(typeof(CombatDisplacementMode), mode) || !double.IsFinite(x) || !double.IsFinite(y) ||
                    mode == CombatDisplacementMode.Fixed && x == 0 && y == 0)
                    throw new ArgumentException("Missing displacement direction.");
                this.amount = amount; this.x = x; this.y = y; this.mode = mode;
            }
            private bool TryResolveDirection(ICombatReactionWorld world, CombatEvent fact, out double dx, out double dy)
            {
                if (mode == CombatDisplacementMode.Fixed) { dx = x; dy = y; return dx != 0 || dy != 0; }
                if (mode == CombatDisplacementMode.RadialFromOrigin)
                {
                    if (!StringComparer.Ordinal.Equals(fact.Origin, fact.Target) &&
                        world is ICombatRadialDisplacementWorld radial &&
                        radial.TryReadRadialDirection(fact.Origin, fact.Target, out dx, out dy) &&
                        (dx != 0 || dy != 0))
                        return true;
                    if (fact.DirectionX != 0 || fact.DirectionY != 0) { dx = fact.DirectionX; dy = fact.DirectionY; return true; }
                    if (x != 0 || y != 0) { dx = x; dy = y; return true; }
                    dx = 0; dy = 0; return false;
                }
                dx = fact.DirectionX; dy = fact.DirectionY;
                return dx != 0 || dy != 0;
            }
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed)
            {
                double impulse = amount.Resolve(fact, consumed);
                if (impulse == 0) return true;
                return TryResolveDirection(world, fact, out double dx, out double dy) &&
                    world.TryDisplace(fact.Target, fact.Source, dx, dy, impulse);
            }
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) =>
                amount.Resolve(fact, consumed) == 0 ||
                TryResolveDirection(world, fact, out _, out _) && world.CanDisplace(fact.Target);
        }
        private sealed class EmissionEffect : CombatEffectDefinition
        {
            private readonly string channel; private readonly CombatEffectAmount amount;
            internal EmissionEffect(string channel, CombatEffectAmount amount) : base(amount) { CombatDefinitionRules.Key(channel); this.channel = channel; this.amount = amount; }
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.TryEmit(fact.Target, channel, amount.Resolve(fact, consumed));
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) => world.CanEmit(fact.Target, channel, amount.Resolve(fact, consumed));
        }
        private sealed class ControlEffect : CombatEffectDefinition
        {
            private readonly CombatControl control; private readonly CombatEffectAmount seconds;
            internal ControlEffect(CombatControl control, CombatEffectAmount seconds) : base(seconds)
            { if (!Enum.IsDefined(typeof(CombatControl), control)) throw new ArgumentException("Unknown control operation."); this.control = control; this.seconds = seconds; }
            public override bool Apply(ICombatReactionWorld world, CombatEvent fact, double consumed) => seconds.Resolve(fact, consumed) == 0 || world.TryControl(fact.Target, fact.Source, control, seconds.Resolve(fact, consumed));
            public override bool CanApply(ICombatReactionWorld world, CombatEvent fact, double consumed) => seconds.Resolve(fact, consumed) == 0 || world.CanControl(fact.Target, control);
        }
    }

    public sealed class CombatReactionDefinition
    {
        public string Id { get; }
        public CombatEventKind Event { get; }
        public string EventTag { get; }
        public int Priority { get; }
        public double Radius { get; }
        public int MaximumTargets { get; }
        public bool HostileOnly { get; }
        public bool StopsEvent { get; }
        public bool SkipUnavailableAreaTargets { get; }
        public CombatReactionVisualCue VisualCue { get; }
        public IReadOnlyList<CombatCondition> Conditions { get; }
        public IReadOnlyList<CombatStatusCost> Costs { get; }
        public IReadOnlyList<CombatEnvironmentCost> EnvironmentCosts { get; }
        public IReadOnlyList<CombatEffectDefinition> Effects { get; }
        public CombatReactionDefinition(string id, CombatEventKind kind, string eventTag, int priority,
            CombatCondition[] conditions, CombatStatusCost[] costs, CombatEffectDefinition[] effects,
            double radius = 0, int maximumTargets = 1, bool hostileOnly = true,
            CombatEnvironmentCost[] environmentCosts = null,
            bool stopsEvent = false, bool skipUnavailableAreaTargets = false,
            CombatReactionVisualCue visualCue = CombatReactionVisualCue.None)
        {
            CombatDefinitionRules.Key(id);
            if (!Enum.IsDefined(typeof(CombatEventKind), kind) || !Enum.IsDefined(typeof(CombatReactionVisualCue), visualCue) ||
                !CombatDefinitionRules.Nonnegative(radius) || maximumTargets <= 0 ||
                conditions == null || costs == null || effects == null || effects.Length == 0 && costs.Length == 0) throw new ArgumentException("Invalid combat reaction: " + id);
            foreach (var condition in conditions) if (condition == null) throw new ArgumentException("Missing reaction condition: " + id);
            foreach (var effect in effects) if (effect == null) throw new ArgumentException("Missing reaction effect: " + id);
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cost in costs) if (cost.Status == null || cost.Amount <= 0 || !keys.Add(cost.Status)) throw new ArgumentException("Invalid or repeated reaction cost: " + id);
            var resources = environmentCosts ?? Array.Empty<CombatEnvironmentCost>();
            keys.Clear();
            foreach (var cost in resources)
                if (cost.Channel == null || !float.IsFinite(cost.Amount) || cost.Amount <= 0 || !keys.Add(cost.Channel))
                    throw new ArgumentException("Invalid or repeated environment cost: " + id);
            Id = id; Event = kind; EventTag = eventTag; Priority = priority; Radius = radius;
            MaximumTargets = maximumTargets; HostileOnly = hostileOnly;
            StopsEvent = stopsEvent; SkipUnavailableAreaTargets = skipUnavailableAreaTargets; VisualCue = visualCue;
            Conditions = Array.AsReadOnly((CombatCondition[])conditions.Clone());
            Costs = Array.AsReadOnly((CombatStatusCost[])costs.Clone());
            EnvironmentCosts = Array.AsReadOnly((CombatEnvironmentCost[])resources.Clone());
            Effects = Array.AsReadOnly((CombatEffectDefinition[])effects.Clone());
        }
    }

    // Only transient causal work lives here. Bodies, items and positions remain in their owners.
    public sealed class CombatReactionResolver
    {
        private readonly ICombatReactionWorld world;
        private readonly Dictionary<CombatEventKind, List<CombatReactionDefinition>> byEvent = new();
        private readonly Queue<CombatEvent> pending = new();
        private readonly HashSet<(string rule, string target)> applied = new();
        private readonly List<string> targets = new();
        private readonly List<string> selectedTargets = new();
        private readonly List<string> committedTargets = new();
        private readonly List<CombatStatusCost> effectiveCosts = new();
        private bool resolving;
        public event Action<CombatReactionNotice> Committed;
        public CombatReactionResolver(ICombatReactionWorld world, CombatReactionDefinition[] reactions)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            if (reactions == null) throw new ArgumentNullException(nameof(reactions));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in reactions)
            {
                if (rule == null || !ids.Add(rule.Id)) throw new ArgumentException("Missing or duplicate combat reaction.");
                if (!byEvent.TryGetValue(rule.Event, out var list)) byEvent.Add(rule.Event, list = new());
                list.Add(rule);
            }
            foreach (var list in byEvent.Values) list.Sort((a, b) => a.Priority != b.Priority ? b.Priority.CompareTo(a.Priority) : StringComparer.Ordinal.Compare(a.Id, b.Id));
        }
        public void Publish(CombatEvent fact)
        {
            pending.Enqueue(fact);
            if (resolving) return;
            resolving = true;
            try
            {
                while (pending.Count > 0) Resolve(pending.Dequeue());
            }
            finally { resolving = false; pending.Clear(); applied.Clear(); targets.Clear(); selectedTargets.Clear(); committedTargets.Clear(); effectiveCosts.Clear(); }
        }
        private void Resolve(CombatEvent fact)
        {
            if (!world.IsAvailable(fact.Target) || !byEvent.TryGetValue(fact.Kind, out var rules)) return;
            foreach (var rule in rules)
            {
                if (rule.EventTag != null && !StringComparer.Ordinal.Equals(rule.EventTag, fact.Tag) || applied.Contains((rule.Id, fact.Target))) continue;
                bool matches = true;
                for (int condition = 0; condition < rule.Conditions.Count; condition++)
                    if (!rule.Conditions[condition].Matches(world, fact)) { matches = false; break; }
                if (!matches || !world.IsAvailable(fact.Target)) continue;
                effectiveCosts.Clear();
                double consumed = 0;
                bool enoughStatus = true;
                for (int costIndex = 0; costIndex < rule.Costs.Count; costIndex++)
                {
                    var cost = rule.Costs[costIndex];
                    double spend = cost.Amount;
                    if (cost.ConsumeAll)
                    {
                        double current = world.ReadStatus(fact.Target, cost.Status);
                        if (!double.IsFinite(current) || current < cost.Amount) { enoughStatus = false; break; }
                        spend = current;
                    }
                    effectiveCosts.Add(new CombatStatusCost(cost.Status, spend, cost.ConsumeAll));
                    consumed += spend;
                }
                if (!enoughStatus) continue;
                for (int cost = 0; cost < rule.EnvironmentCosts.Count; cost++) consumed += rule.EnvironmentCosts[cost].Amount;
                if (!double.IsFinite(consumed)) throw new OverflowException("Combat reaction input sum overflow: " + rule.Id);
                targets.Clear(); targets.Add(fact.Target);
                if (rule.Radius > 0) world.CollectNearby(fact.Target, fact.Source, rule.Radius, rule.HostileOnly, targets);
                // Reject a reaction before spending its statuses when an output has no valid owner.
                // Outputs execute synchronously; callbacks only append to the causal queue.
                selectedTargets.Clear();
                bool ready = true;
                for (int i = 0; i < targets.Count && selectedTargets.Count < rule.MaximumTargets; i++)
                {
                    string target = targets[i];
                    bool duplicate = false;
                    for (int j = 0; j < i; j++) if (targets[j] == target) { duplicate = true; break; }
                    if (duplicate || !world.IsAvailable(target) || applied.Contains((rule.Id, target))) continue;
                    var hit = fact.ForTarget(target);
                    bool targetReady = true;
                    for (int effectIndex = 0; effectIndex < rule.Effects.Count; effectIndex++)
                    {
                        var effect = rule.Effects[effectIndex];
                        effect.ValidateMagnitude(hit, consumed);
                        if (!effect.CanApply(world, hit, consumed)) { targetReady = false; break; }
                    }
                    if (!targetReady)
                    {
                        if (!rule.SkipUnavailableAreaTargets || StringComparer.Ordinal.Equals(target, fact.Target))
                        {
                            ready = false;
                            break;
                        }
                        continue;
                    }
                    selectedTargets.Add(target);
                }
                if (!ready || selectedTargets.Count == 0 || !world.TryConsumeInputs(fact.Target, effectiveCosts, rule.EnvironmentCosts)) continue;
                // Claim before outputs: emitted status events belong to the same causal chain.
                applied.Add((rule.Id, fact.Target));
                committedTargets.Clear();
                for (int i = 0; i < selectedTargets.Count; i++)
                {
                    string target = selectedTargets[i];
                    if (!world.IsAvailable(target)) continue;
                    if (target != fact.Target && !applied.Add((rule.Id, target))) continue;
                    committedTargets.Add(target);
                    var hit = fact.ForTarget(target);
                    for (int effectIndex = 0; effectIndex < rule.Effects.Count; effectIndex++)
                    {
                        var effect = rule.Effects[effectIndex];
                        if (!world.IsAvailable(target)) break;
                        // Earlier committed outputs may exhaust the last tissue. Only further
                        // tissue damage is omitted; impulse and environmental outputs still run.
                        if (effect.SkipExhaustedDamage(world, target)) continue;
                        if (!effect.Apply(world, hit, consumed)) throw new InvalidOperationException("Committed combat reaction failed: " + rule.Id + " / " + target);
                    }
                }
                if (Committed != null && committedTargets.Count > 0)
                    Committed.Invoke(new CombatReactionNotice(rule.Id, rule.VisualCue, fact.Target, consumed, committedTargets));
                if (rule.StopsEvent) break;
            }
        }
    }
}
