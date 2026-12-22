using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        private CombatReactionResolver combatReactions;
        private CombatStatusDefinition[] combatStatusDefinitions;
        private CombatReactionDefinition[] combatReactionDefinitions;
        private ForcedMotionProfile forcedMotionProfile;
        private WorldCombatReactions combatReactionWorld;
        private readonly Dictionary<string, (CellCoord cell, CellCoord threat, CombatControl kind, long revision, CellCoord goal)> combatSteering = new(StringComparer.Ordinal);
        public event Action<CombatReactionNotice> CombatReactionCommitted;
        internal void ConfigureCombatReactions(CombatStatusDefinition[] statuses, CombatReactionDefinition[] reactions)
        {
            if (combatReactions != null) throw new InvalidOperationException("Combat reactions already configured.");
            var mergedStatuses = EnsureElementalSurfaceStatuses(statuses);
            combatReactionWorld = new WorldCombatReactions(this);
            var resolver = new CombatReactionResolver(combatReactionWorld, reactions);
            resolver.Committed += OnCombatReactionCommitted;
            actors.Bodies.ConfigureCombatStatuses(mergedStatuses, resolver.Publish);
            combatStatusDefinitions = mergedStatuses;
            combatReactionDefinitions = (CombatReactionDefinition[])reactions.Clone();
            combatReactions = resolver;
            actors.Moved += PublishCombatMovement;
            Shops.Moved += PublishCombatMovement;
            Defense.Moved += PublishCombatMovement;
            workforce.Construction.Workforce.BindCombatSteering(ReadCombatSteering);
            Shops.BindCombatSteering(ReadCombatSteering);
            Defense.BindCombatSteering(ReadCombatSteering);
        }
        private void OnCombatReactionCommitted(CombatReactionNotice notice)
        {
            if (liquids != null && actors.TryFind(notice.OriginTarget, out var person) && !person.OnExpedition)
            {
                if (notice.VisualCue == CombatReactionVisualCue.Explosion)
                    TryIgniteLiquidPoolInternal(person.Cell);
                else if (notice.VisualCue == CombatReactionVisualCue.ShockChain)
                    TryElectrifyLiquidPool(person.Cell, null, Math.Max(1.0, notice.ConsumedAmount), out _);
            }
            CombatReactionCommitted?.Invoke(notice);
        }

        // Ensures baseline surface/elemental statuses (#wet, #oil, #combat-protected) exist unless authored SO overrides them.
        private static CombatStatusDefinition[] EnsureElementalSurfaceStatuses(CombatStatusDefinition[] authored)
        {
            var list = new List<CombatStatusDefinition>(authored.Length + 3);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < authored.Length; i++)
            {
                list.Add(authored[i]);
                if (authored[i] != null) ids.Add(authored[i].Id);
            }
            void Ensure(string id, string label, double max, double seconds, StatusStacking stacking)
            {
                if (!ids.Contains(id))
                    list.Add(new CombatStatusDefinition(id, label, max, seconds, 0, 0, stacking, StatusDuration.Refresh, false));
            }
            Ensure("#wet", "젖음", 3, 10, StatusStacking.Add);
            Ensure("#oil", "기름", 3, 12, StatusStacking.Add);
            Ensure("#combat-protected", "보호", 3, 6, StatusStacking.Maximum);
            return list.ToArray();
        }
        private CellCoord? ReadCombatSteering(string actor, CellCoord cell)
        {
            if (actors.Bodies.AreCombatActionsBlocked(actor)) return cell;
            if (!actors.Bodies.TryReadCombatControl(actor, out var control)) { combatSteering.Remove(actor); return null; }
            if (!workforce.Construction.Workforce.TryReadTraversalPolicy(actor, out var policy) && !Shops.TryReadTraversalPolicy(actor, out policy) &&
                !Defense.TryReadTraversalPolicy(actor, out policy)) return cell;
            long revision = Navigation.GetTraversalRevision(policy);
            if (combatSteering.TryGetValue(actor, out var cached) && cached.cell == cell && cached.threat == control.Threat &&
                cached.kind == control.Kind && cached.revision == revision) return cached.goal;
            var goal = DungeonStory.World.Tactics.CombatSteering.Choose(control.Kind, control.Threat, cell, Navigation, policy);
            combatSteering[actor] = (cell, control.Threat, control.Kind, revision, goal);
            return goal;
        }
        private void CopyCombatReactionsTo(GridWorld candidate)
        {
            if (combatReactions != null) candidate.ConfigureCombatReactions(combatStatusDefinitions, combatReactionDefinitions);
            if (forcedMotionProfile != null) candidate.ConfigureForcedMotion(forcedMotionProfile);
        }
        internal void ConfigureForcedMotion(ForcedMotionProfile profile)
        {
            if (profile == null || forcedMotionProfile != null) throw new InvalidOperationException("Missing or already bound forced motion profile.");
            workforce.Construction.Workforce.ConfigureForcedMotion(profile, OnCombatLanding,ReadSurfaceIceCoverage);
            Shops.ConfigureForcedMotion(profile, OnCombatLanding,ReadSurfaceIceCoverage);
            Defense.ConfigureForcedMotion(profile, OnCombatLanding,ReadSurfaceIceCoverage);
            forcedMotionProfile = profile;
        }
        private void OnCombatLanding(string actor, double injury)
        {
            if (injury > 0 && !actors.TryApplyCombatHit(actor, unchecked((uint)(SimulatedWorkSeconds / WorkStepSeconds) + 1), injury, out _))
                throw new InvalidOperationException("Cannot apply landing injury to " + actor);
            NotifyLandingInLiquid(actor);
            combatReactions?.Publish(new CombatEvent(CombatEventKind.Landed, null, null, actor, injury));
        }
        private void PublishCombatMovement(string actor, CellCoord previous, CellCoord next)
        {
            if (previous == next) return;
            double x = next.X - previous.X, y = next.Y - previous.Y;
            equipment.FaceGuard(actor, x, y);
            combatReactions?.Publish(new CombatEvent(CombatEventKind.Moved, null, actor, actor, Math.Sqrt(x*x+y*y), x, y));
        }
        private void PublishCombatImpact(WeaponOutcome outcome)
        {
            if (combatReactions == null || outcome.Kind != WeaponOutcomeKind.Hit || outcome.Engagement.Site != WorldSites.Local) return;
            var attack = outcome.Engagement;
            var fact = new CombatEvent(CombatEventKind.Impact, outcome.ImpactTag, attack.Attacker, attack.Defender,
                outcome.Damage.Amount, attack.ToX - attack.FromX, attack.ToY - attack.FromY);
            combatReactions.Publish(fact);
            if (actors.TryFind(attack.Defender, out var defenderBody) && !defenderBody.OnExpedition)
                NotifyCombatElementAtCell(defenderBody.Cell, outcome.ImpactTag, attack.Attacker, outcome.Damage.Amount);
            if (outcome.AmmunitionImpactTag != null && outcome.AmmunitionImpactTag != outcome.ImpactTag)
            {
                combatReactions.Publish(new CombatEvent(CombatEventKind.Impact, outcome.AmmunitionImpactTag, attack.Attacker, attack.Defender,
                    outcome.Damage.Amount, attack.ToX - attack.FromX, attack.ToY - attack.FromY));
                if (actors.TryFind(attack.Defender, out var ammoBody) && !ammoBody.OnExpedition)
                    NotifyCombatElementAtCell(ammoBody.Cell, outcome.AmmunitionImpactTag, attack.Attacker, outcome.Damage.Amount);
            }
        }
        private bool TryImpulse(string actor, string source, double x, double y, double magnitude)
        {
            if (magnitude == 0) return true;
            if (forcedMotionProfile == null || !actors.TryFind(actor, out var person)) return false;
            if (x == 0 && y == 0 && source != null && actors.TryFind(source, out var origin))
            { x = person.Cell.X - origin.Cell.X; y = person.Cell.Y - origin.Cell.Y; }
            if (x == 0 && y == 0) return false;
            double factor = actors.Bodies.ReadCombatFactor(actor, CombatFactor.KnockbackResistance);
            double impulse = magnitude / Math.Max(1, factor);
            if (!actors.Bodies.TryReadBodyMass(actor, out double mass)) return false;
            Func<string,int> itemMass=((DungeonStory.World.Construction.IConstructionItemRules)FacilitySimulation).GetItemMassGrams;
            individualItems.TryReadContainerMassGrams(DungeonStory.World.Inventory.IndividualContainerKey.Character(actor),itemMass,out long possessions);
            // Worn items remain in this same personal container; do not add the loadout twice.
            mass+=possessions*.001+equipment.ReadLoadedAmmunitionMassGrams(actor,itemMass)*.001;
            if(Shops.TryReadCarriedMassGrams(actor,itemMass,out long commerce))mass+=commerce*.001;
            if(Defense.TryReadCarriedMassGrams(actor,itemMass,out long loot))mass+=loot*.001;
            if(Defense.TryReadHostileCapture(actor,out var captive,out bool carrying) && carrying)
            {
                if(!actors.Bodies.TryReadBodyMass(captive,out double captiveMass))return false;
                individualItems.TryReadContainerMassGrams(DungeonStory.World.Inventory.IndividualContainerKey.Character(captive),itemMass,out long captiveItems);
                mass+=captiveMass+captiveItems*.001+equipment.ReadLoadedAmmunitionMassGrams(captive,itemMass)*.001;
            }
            return workforce.Construction.Workforce.TryApplyImpulse(actor, x, y, impulse, mass, 0) ||
                Shops.TryApplyImpulse(actor, x, y, impulse, mass, 0) || Defense.TryApplyImpulse(actor, x, y, impulse, mass, 0);
        }
        private sealed class WorldCombatReactions : ICombatReactionWorld, ICombatReactionDamageState, ICombatSurfaceFreezingWorld, ICombatRadialDisplacementWorld, ICombatExtinguishWorld
        {
            private readonly GridWorld world;
            private readonly EnvironmentEmission[] emission = new EnvironmentEmission[1];
            private uint seed = 1;
            internal WorldCombatReactions(GridWorld world) => this.world = world;
            public bool TryExtinguishBurn(string actor, double fraction) =>
                IsAvailable(actor) && world.actors.TrySuppressBurning(actor, Math.Clamp(fraction, 0, 1));
            public bool TryReadRadialDirection(string originActor, string targetActor, out double x, out double y)
            {
                x = 0; y = 0;
                if (!Position(originActor, out var origin) || !Position(targetActor, out var target)) return false;
                x = target.X - origin.X;
                y = target.Y - origin.Y;
                return x != 0 || y != 0;
            }
            public bool CanFreezeSurface(string actor,double maximumWaterUnits)=>world.actors.TryFind(actor,out var person) &&
                world.surfacePrecipitation?.CanFreezeSurface(person.Cell,maximumWaterUnits)==true;
            public bool TryFreezeSurface(string actor,double maximumWaterUnits)=>world.actors.TryFind(actor,out var person) &&
                world.surfacePrecipitation?.TryFreezeSurface(person.Cell,maximumWaterUnits)==true;
            private bool Position(string actor, out CellCoord cell)
            {
                cell = default;
                if (!world.actors.TryFind(actor, out var body) || body.OnExpedition) return false;
                cell = body.Cell; return world.Grid.Contains(cell);
            }
            public bool IsAvailable(string actor) => Position(actor, out _) && world.actors.TryReadParticipantHealth(actor, out _);
            public double ReadStatus(string actor, string status) => world.actors.Bodies.ReadCombatStatus(actor, status);
            public bool CanAddStatus(string actor, string status, double amount) => IsAvailable(actor) && world.actors.Bodies.CanAddCombatStatus(actor, status, amount);
            public bool IsDamageExhausted(string actor) => IsAvailable(actor) && world.actors.Bodies.IsWeaponDamageExhausted(actor);
            public bool CanDamage(string actor, WeaponDamage damage) => IsAvailable(actor) && world.actors.Bodies.CanReceiveWeaponDamage(actor);
            public bool CanDisplace(string actor) => world.forcedMotionProfile != null && Position(actor, out _) &&
                (world.workforce.Construction.Workforce.CanApplyImpulse(actor) || world.Shops.CanApplyImpulse(actor) || world.Defense.CanApplyImpulse(actor));
            public bool CanEmit(string actor, string channel, double amount) => amount <= float.MaxValue && Position(actor, out var cell) && world.simulation.Environment.CanReceiveEmission(channel, cell);
            public bool CanControl(string actor, CombatControl control) => IsAvailable(actor);
            public bool CanBlockMana(string actor) => IsAvailable(actor);
            public bool TryBlockMana(string actor, double seconds) => world.actors.TryApplyCombatStatus(actor, 0, 0, seconds, 0, 0);
            public bool CanIgnite(string actor, double dose) => Position(actor, out var cell) && world.fire.Ignition.CanExposeAt(cell, dose);
            public bool TryIgnite(string actor, double dose) => Position(actor, out var cell) && world.fire.Ignition.TryExposeAt(cell, dose);
            public bool CanBleed(string actor) => IsAvailable(actor) && world.actors.Bodies.CanApplyCombatBloodLoss(actor);
            public bool TryReadEnvironment(string actor, string channel, out double value)
            { value = 0; if (!Position(actor, out var cell) || !world.Environment.Query.TryGetValue(channel, cell, out float sample)) return false; value = sample; return true; }
            public bool TryConsumeInputs(string actor, IReadOnlyList<CombatStatusCost> statuses, IReadOnlyList<CombatEnvironmentCost> environment)
            {
                if (!Position(actor, out var cell)) return false;
                // Neither owner publishes callbacks during consumption. Check all gas
                // inputs before the body's atomic status claim, then commit synchronously.
                for (int i = 0; i < environment.Count; i++)
                    if (!world.simulation.Environment.CanConsumeGas(environment[i].Channel, cell, environment[i].Amount)) return false;
                if (!world.actors.Bodies.TryConsumeCombatStatuses(actor, statuses)) return false;
                for (int i = 0; i < environment.Count; i++)
                    if (!world.simulation.Environment.TryConsumeGas(environment[i].Channel, cell, environment[i].Amount))
                        throw new InvalidOperationException("Prepared combat gas consumption failed: " + environment[i].Channel);
                return true;
            }
            public bool CanCorrodeArmor(string actor) => IsAvailable(actor);
            public bool TryCorrodeArmor(string actor, double fraction) => world.equipment.TryCorrodeArmor(actor, fraction);
            public bool TryAddStatus(string actor, string status, double amount, string source) => world.actors.Bodies.TryAddCombatStatus(actor, status, amount, source);
            public bool TryDamage(string actor, string source, WeaponDamage damage) => world.actors.TryApplyWeaponDamage(actor, unchecked(++seed),
                new BodyDamage(damage.Amount, damage.Penetration, (BodyDamageKind)damage.Kind, damage.Nonlethal, damage.ArmorWear), out _, source, world.runeHostPort?.BacklashActive == true);
            public bool TryDisplace(string actor, string source, double x, double y, double impulse) => world.TryImpulse(actor, source, x, y, impulse);
            public bool TryEmit(string actor, string channel, double amount)
            {
                if (!CanEmit(actor, channel, amount) || !Position(actor, out var cell)) return false;
                emission[0] = new EnvironmentEmission(channel, cell, (float)amount); world.simulation.Environment.Emissions.Deposit(emission); return true;
            }
            public bool TryControl(string actor, string source, CombatControl control, double seconds)
            {
                if (!Position(actor, out var cell)) return false;
                if (source != null && Position(source, out var threat)) cell = threat;
                return world.actors.Bodies.TryApplyCombatControl(actor, control, cell, seconds);
            }
            public bool TryBleed(string actor, double fraction) => world.actors.Bodies.TryApplyCombatBloodLoss(actor, fraction);
            public bool TryBurn(string actor, double potency, double seconds) => world.actors.TryApplyCombatStatus(actor, 0, 0, 0, seconds, potency);
            public void CollectNearby(string origin, string source, double radius, bool hostileOnly, List<string> output)
            {
                if (!Position(origin, out var center)) return;
                bool sourceKnown = source != null && world.Residents.TryReadAllegiance(source, out _);
                world.Residents.TryReadAllegiance(sourceKnown ? source : origin, out var side);
                foreach (var actor in world.actors.Members)
                {
                    if (actor.Id == origin || !IsAvailable(actor.Id) ||
                        !world.actors.TryReadParticipantHealth(actor.Id, out var health) || health.Down) continue;
                    if (world.runeHostPort?.ExcludeFromReaction(actor.Id) == true) continue;
                    if (hostileOnly && (!world.Residents.TryReadAllegiance(actor.Id, out var other) ||
                        (sourceKnown ? (other == CharacterAllegiance.Hostile) == (side == CharacterAllegiance.Hostile) : other != side))) continue;
                    double dx = actor.Cell.X - center.X, dy = actor.Cell.Y - center.Y;
                    if (dx*dx+dy*dy <= radius*radius && world.Grid.HasLineOfSight(center, actor.Cell)) output.Add(actor.Id);
                }
                // Stable order makes bounded propagation independent of dictionary insertion history.
                output.Sort(StringComparer.Ordinal);
                output.Remove(origin); output.Insert(0, origin);
            }
        }
    }
}
