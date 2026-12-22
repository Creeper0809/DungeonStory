using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Fire;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    // Only routes committed effects to their existing state owners.
    internal sealed class WorldTrapEffects : IDefenseEffects, ICombatTrapEffects, IBoundaryTrapEffects
    {
        private readonly GridWorld world;
        private readonly ActorPopulation actors;
        private readonly EnvironmentSimulation environment;
        private readonly IFireIgnition ignition;
        private readonly ICombatTrapEffects combat;
        private readonly IBoundaryTrapEffects boundaries;
        private readonly EnvironmentEmission[] emission = new EnvironmentEmission[1];
        private uint sequence = 1;
        internal WorldTrapEffects(ActorPopulation actors, EnvironmentSimulation environment, IFireIgnition ignition, ICombatTrapEffects combat, IBoundaryTrapEffects boundaries, GridWorld world = null)
        { this.world = world; this.actors = actors; this.environment = environment; this.ignition = ignition ?? throw new ArgumentNullException(nameof(ignition)); this.combat = combat; this.boundaries = boundaries; }
        public bool CanPublishCombat(string tag, string actor, double amount, double x, double y, out string reason) => combat.CanPublishCombat(tag, actor, amount, x, y, out reason);
        public bool TryPublishCombat(string tag, string actor, double amount, double x, double y) => combat.TryPublishCombat(tag, actor, amount, x, y);
        public bool CanOpenBoundary(BoundaryCoord edge, bool open, out string reason) => boundaries.CanOpenBoundary(edge, open, out reason);
        public bool TryOpenBoundary(BoundaryCoord edge, bool open) => boundaries.TryOpenBoundary(edge, open);
        public bool CanApply(TrapEffectPreview effect, string characterId, CellCoord cell, out string reason)
        {
            bool accepted = effect.Definition.TargetsActor
                ? actors.TryReadParticipantHealth(characterId, out _) || world?.TryReadTrainingDummy(characterId, out _) == true
                : effect.Ignites ? ignition.CanExposeAt(cell, effect.Amount)
                : effect.Amount <= float.MaxValue && environment.CanReceiveEmission(effect.Relation ?? throw new InvalidOperationException("Environment trap effect has no channel."), cell);
            reason = accepted ? null : effect.Ignites ? "점화 노출을 받을 가연성 대상이 없습니다." : "효과를 받을 신체 또는 환경 채널이 없습니다.";
            return accepted;
        }
        public bool TryImpact(string characterId, WeaponVerb attack, double damage, double penetration) =>
            world?.TryReadTrainingDummy(characterId, out _) == true ? world.StrikeTrainingDummy(characterId, damage) :
            actors.TryApplyWeaponDamage(characterId, unchecked(++sequence),
                new BodyDamage(damage, penetration, (BodyDamageKind)attack.DamageKind), out _, characterId);
        public bool TryStatus(string characterId, AmmunitionEffects status, double potency, double duration) =>
            world?.TryReadTrainingDummy(characterId, out _) == true || actors.TryApplyCombatStatus(characterId, 0,
                (status & AmmunitionEffects.Tranquilized) != 0 ? duration : 0,
                (status & AmmunitionEffects.ManaBlocked) != 0 ? duration : 0,
                (status & AmmunitionEffects.Burning) != 0 ? duration : 0,
                (status & AmmunitionEffects.Burning) != 0 ? potency : 0);
        public bool TryIgnite(CellCoord cell, double dose) => ignition.TryExposeAt(cell, dose);
        public bool TryHeat(CellCoord cell, double amount) => TryChannel(cell, EnvironmentChannels.Temperature, amount);
        public bool TryChannel(CellCoord cell, string channel, double amount)
        {
            if (!double.IsFinite(amount) || amount < 0 || amount > float.MaxValue || !environment.CanReceiveEmission(channel, cell)) return false;
            emission[0] = new EnvironmentEmission(channel, cell, (float)amount);
            environment.Emissions.Deposit(emission);
            return true;
        }
    }
}
