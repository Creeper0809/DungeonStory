using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Equipment
{
    // Each returned object carries only the capability assigned by composition.
    internal static class EquipmentPorts
    {
        internal static IEquipmentCommands Commands(EquipmentWardrobe owner) => new CommandPort(owner);
        internal static IEquipmentQuery Query(EquipmentWardrobe owner) => new QueryPort(owner);
        internal static IEquipmentWork Work(EquipmentWardrobe owner) => new WorkPort(owner);
        internal static IBodyProtection Protection(EquipmentWardrobe owner) => new ProtectionPort(owner);
        internal static ICharacterArmament Armament(EquipmentWardrobe owner) => new ArmamentPort(owner);
        internal static ICharacterWeaponUse WeaponUse(ICharacterWeaponUse owner) => new WeaponUsePort(owner);

        private sealed class CommandPort : IEquipmentCommands
        {
            private readonly EquipmentWardrobe owner;
            internal CommandPort(EquipmentWardrobe owner) => this.owner = owner;
            public bool TryRequestEquip(string actor, string instance, out string reason, string replacing = null) => owner.TryRequestEquip(actor, instance, out reason, replacing);
            public bool TryCancelEquipOrder(string actor, out string reason) => owner.TryCancelEquipOrder(actor, out reason);
            public bool TryUnequip(string actor, string instance, out string reason) => owner.TryUnequip(actor, instance, out reason);
            public bool TryAssignPolicy(IReadOnlyList<string> actors,string policy,double minimumCondition,out string reason)=>owner.TryAssignPolicy(actors,policy,minimumCondition,out reason);
            public bool TrySetAlwaysArmed(string actor, bool enabled, out string reason) => owner.TrySetAlwaysArmed(actor, enabled, out reason);
            public bool TrySelectWeaponMode(string actor, WeaponFireMode mode, int verb, out string reason) => owner.TrySelectWeaponMode(actor, mode, verb, out reason);
            public bool TrySelectAmmunition(string actor, string item, out string reason) => owner.TrySelectAmmunition(actor, item, out reason);
            public bool TryReloadWeapon(string actor, out string reason) => owner.TryReloadWeapon(actor, out reason);
            public bool TryCancelWeaponReload(string actor, out string reason) => owner.TryCancelWeaponReload(actor, out reason);
            public bool TryUnloadWeapon(string actor, out string reason) => owner.TryUnloadWeapon(actor, out reason);
        }
        private sealed class QueryPort : IEquipmentQuery
        {
            private readonly EquipmentWardrobe owner;
            internal QueryPort(EquipmentWardrobe owner) => this.owner = owner;
            public long Revision => owner.Revision;
            public IReadOnlyList<EquipmentPolicyDefinition> Policies => owner.Policies;
            public EquipmentPolicyAssignment ReadPolicy(string actor)=>owner.ReadPolicy(actor);
            public bool IsAlwaysArmed(string actor) => owner.IsAlwaysArmed(actor);
            public IReadOnlyList<EquipmentDefinition> Definitions => owner.Definitions;
            public bool TryReadWeapon(string actor, out WeaponUseView weapon) => owner.TryReadWeapon(actor, out weapon);
            public void CollectWeaponOutcomes(long after, List<WeaponOutcome> output) => owner.CollectWeaponOutcomes(after, output);
            public IReadOnlyList<EquippedItemView> ReadLoadout(string actor) => owner.ReadLoadout(actor);
            public EquipDecision EvaluateEquip(string actor, string instance, string replacing = null) => owner.EvaluateEquip(actor, instance, replacing);
            public bool TryReadTask(string actor, out EquipmentTask task) => owner.TryReadTask(actor, out task);
            public double ReadWarmth(string actor) => owner.ReadWarmth(actor);
            public bool TryReadAttack(string actor, out CharacterAttack attack) => owner.TryReadAttack(actor, out attack);
        }
        private sealed class WorkPort : IEquipmentWork
        {
            public bool HasWork(string actor)=>owner.HasWork(actor);
            public void FailWork(string actor,string reason)=>owner.FailWork(actor,reason);
            public bool TryBeginWork(string actor,out string reason)=>owner.TryBeginWork(actor,out reason);
            private readonly EquipmentWardrobe owner;
            internal WorkPort(EquipmentWardrobe owner) => this.owner = owner;
            public bool TryReadTask(string actor, out EquipmentTask task) => owner.TryReadResidentEquipmentTask(actor, out task);
            public bool Collect(long task, string actor, double capacityFactor, out string reason) =>
                owner.CheckAutoWear(task, actor, out reason) && owner.Collect(task, actor, capacityFactor, out reason);
            public bool AdvanceWear(long task, string actor, double seconds, out bool completed, out string reason)
            {
                completed = false;
                return owner.CheckAutoWear(task, actor, out reason) && owner.AdvanceWear(task, actor, seconds, out completed, out reason);
            }
        }
        private sealed class ProtectionPort : IBodyDamageProtection, IBodyHeatProtection
        {
            private readonly EquipmentWardrobe owner;
            internal ProtectionPort(EquipmentWardrobe owner) => this.owner = owner;
            public double ResolveInjury(string actor, string slot, double incomingFraction) => owner.ResolveInjury(actor, slot, incomingFraction);
            public double ResolveDamage(string actor, string slot, BodyDamage damage, double tissueMaximum) => owner.ResolveDamage(actor, slot, damage, tissueMaximum);
            public double ResolveBurn(string actor, string slot, double incomingDamage) => owner.ResolveBurn(actor, slot, incomingDamage);
        }
        private sealed class ArmamentPort : ICharacterArmament
        {
            private readonly EquipmentWardrobe owner;
            internal ArmamentPort(EquipmentWardrobe owner) => this.owner = owner;
            public bool TryReadAttack(string actor, out CharacterAttack attack) => owner.TryReadAttack(actor, out attack);
        }
        private sealed class WeaponUsePort : ICharacterWeaponUse
        {
            private readonly ICharacterWeaponUse owner;
            internal WeaponUsePort(ICharacterWeaponUse owner) => this.owner = owner;
            public bool TryReadWeapon(string actor, out WeaponUseView weapon) => owner.TryReadWeapon(actor, out weapon);
            public bool TryReadEngagementWeapon(string actor,double distance,out WeaponSpec definition) => owner.TryReadEngagementWeapon(actor,distance,out definition);
            public void AdvanceWeapon(WeaponEngagement engagement, double seconds) => owner.AdvanceWeapon(engagement, seconds);
            public void InterruptWeapon(string actor) => owner.InterruptWeapon(actor);
        }
    }
}
