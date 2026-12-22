using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Construction;
using DungeonStory.World.Exploration;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Runtime
{
    public sealed partial class GridWorld
    {
        // Hunting uses the same physical bow and combat factors. Only the impact is delayed.
        private sealed class WildlifeCombat : IWildlifeCombat
        {
            private readonly GridWorld world;
            private readonly WorldWeaponCombat combat;
            private readonly List<ItemInstanceView> bag = new();
            internal WildlifeCombat(GridWorld world, WorldWeaponCombat combat)
            { this.world = world; this.combat = combat; }

            public bool Visible(CellCoord cell) =>
                world.Exploration == null || world.Exploration.Read(cell) == CellKnowledge.Visible;
            public bool Charge(string actor, double damage, CellCoord source) =>
                combat.TryApplyWeaponDamage(actor, unchecked((uint)(world.Facilities.SimulatedSeconds * 10310 + source.X)),
                    new WeaponDamage(damage, 1, WeaponDamageKind.Blunt, false));

            public bool Wearing(string actor, string tool) => GetWeapon(actor, tool, false, out _);
            private bool GetWeapon(string actor, string tool, bool borrowed, out ItemInstanceView item)
            {
                item = default;
                if (!borrowed)
                {
                    foreach (var worn in world.equipment.Query.ReadLoadout(actor))
                        if (worn.Definition.Item == tool && worn.Usable)
                            return world.individualItems.TryRead(worn.Instance, out item);
                    return false;
                }
                bag.Clear();
                world.individualItems.Collect(IndividualContainerKey.Character(actor), bag);
                foreach (var held in bag)
                    if (held.Item == tool && held.Reserved && held.Condition > 0)
                    { item = held; return true; }
                return false;
            }

            public bool TryPrepare(string actor, WildlifeProfile profile, CellCoord target, double distance, bool borrowed, out HuntingShot shot)
            {
                shot = default;
                if (!combat.TryReadCombatant(actor, out var user) || user.Down || !user.CanAct || user.AttackSpeed <= 0) return false;
                // Both current tools use a projectile. The work formula already applies aptitude.
                string skill = world.CombatWorkSkill(actor, true, out _, out _, out _);
                if (!world.TryReadPerformance(actor, world.actions.Hunting, skill, null, out double rate) || rate <= 0) return false;
                rate *= user.AttackSpeed;
                double light = 1;
                if (world.explorationDefinition != null && world.Environment.Query.TryGetValue(world.explorationDefinition.LightChannel, target, out var level)
                    && level < world.explorationDefinition.LightThreshold) light = .74;
                double chance = WeaponRules.RangedHit(user.Shooting, user.Dexterity, 1, WeaponFireMode.Aimed,
                    user.Health, light, 1 - .15 * world.Weather.PrecipitationIntensity, user.Suppression) * user.RangedAccuracy;
                if (profile.Ammunition == null)
                {
                    shot = new HuntingShot(4, .7 / rate, 8, 6, Math.Clamp(chance * 1.45, .1, .95));
                    return distance <= shot.Range;
                }
                if (!GetWeapon(actor, profile.Tool, borrowed, out var bow)) return false;
                foreach (var model in world.equipment.Query.Definitions)
                {
                    if (model.Item != profile.Tool) continue;
                    foreach (var feature in model.Features)
                    {
                        var spec = feature.Weapon;
                        if (spec == null || !spec.TryReadRange(distance, out var band)) continue;
                        foreach (var verb in spec.Verbs)
                        {
                            if (verb.Kind != WeaponAttackKind.Projectile) continue;
                            foreach (var ammo in spec.Ammunition)
                            {
                                if (ammo.Item != profile.Ammunition) continue;
                                double damage = WeaponRules.Damage(verb, user.Shooting, user.Dexterity, user.Melee, user.Strength,
                                    band.Damage, 1, spec.Material.Damage * spec.GrowthBaseMultiplier, user.Health, 1);
                                double hit = chance * band.Accuracy * (1 - WeaponRules.Evasion(profile.Evasion, 0, verb.Tracking, 0, false));
                                shot = new HuntingShot(spec.MaximumRange, (spec.ReloadSeconds + verb.Seconds) / rate,
                                    verb.ProjectileSpeed, damage * ammo.DamageAt(band.Band, false), Math.Clamp(hit, .05, .95));
                                return true;
                            }
                        }
                    }
                }
                return false;
            }

            public void CreditShot(string actor) =>
                world.performance.Credit(actor, world.combatFormulas.HitFormula(WeaponAttackKind.Projectile), 1);

            public double ButcheryRate(string actor) => world.performance.Rate(actor, world.actions.Butchery);

            public void RecordKill(string actor, CellCoord cell) =>
                world.residentSimulation.RecordCharacterExperience(actor, "사냥 성공", cell);

            public void CreditButchery(string actor, double work) =>
                world.performance.Credit(actor, world.actions.Butchery, work);

            public bool Release(string actor, WildlifeProfile profile, bool borrowed, double accuracy, ref uint random, out bool onTarget)
            {
                onTarget = false;
                if (profile.Ammunition != null)
                {
                    if (!GetWeapon(actor, profile.Tool, borrowed, out var bow)) return false;
                    foreach (var model in world.equipment.Query.Definitions)
                        if (model.Item == profile.Tool)
                            foreach (var feature in model.Features)
                                if (feature.Weapon is WeaponSpec spec)
                                {
                                    if (!world.individualItems.TryWear(bow.Id, 1 / spec.MaximumDurability)) return false;
                                    onTarget = WeaponRules.Roll(ref random) < accuracy;
                                    return true;
                                }
                    return false;
                }
                onTarget = WeaponRules.Roll(ref random) < accuracy;
                return true;
            }
        }
    }
}
