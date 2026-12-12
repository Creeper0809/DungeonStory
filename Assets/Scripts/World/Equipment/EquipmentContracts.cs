using DungeonStory.World.Residents;
using DungeonStory.World.Combat;
using System;
using System.Collections.Generic;

namespace DungeonStory.World.Equipment
{
    public readonly struct EquipmentBinding
    {
        public string Slot { get; }
        public string Kind { get; }
        public double MinimumFunction { get; }
        public EquipmentBinding(string slot, string kind, double minimumFunction)
        { Slot = slot; Kind = kind; MinimumFunction = minimumFunction; }
    }
    public readonly struct EquippedItemView
    {
        public string Instance { get; }
        public EquipmentDefinition Definition { get; }
        public IReadOnlyList<EquipmentBinding> Bindings { get; }
        public double Condition { get; }
        public bool Usable { get; }
        public string UnusableReason { get; }
        internal EquippedItemView(string instance, EquipmentDefinition definition, IReadOnlyList<EquipmentBinding> bindings, double condition, bool usable)
        { Instance = instance; Definition = definition; Bindings = bindings; Condition = condition; Usable = usable;
          UnusableReason = usable ? null : condition <= 0 ? "장비가 파손됐습니다." : "필요한 신체 부위를 사용할 수 없습니다."; }
    }
    public readonly struct EquipDecision
    {
        public bool Allowed { get; }
        public string Reason { get; }
        public IReadOnlyList<EquipmentBinding> Bindings { get; }
        internal EquipDecision(string error, EquipmentBinding[] bindings = null)
        { Allowed = error == null; Reason = error; Bindings = bindings == null ? Array.Empty<EquipmentBinding>() : Array.AsReadOnly(bindings); }
    }
    public enum EquipmentTaskKind { Equip, Return, WeaponSwitch, Unequip }
    public readonly struct EquipmentTask
    {
        public long Id { get; }
        public string Actor { get; }
        public string Instance { get; }
        public string Source { get; }
        public string Destination { get; }
        public bool NeedsTransport => Source != Destination;
        public double Progress { get; }
        public EquipmentTaskKind Kind { get; }
        internal EquipmentTask(long id, string actor, string instance, string source, string destination, double progress, EquipmentTaskKind kind=EquipmentTaskKind.Equip)
        { Id = id; Actor = actor; Instance = instance; Source = source; Destination = destination; Progress = progress; Kind=kind; }
    }
    public interface IEquipmentCommands : IWeaponCommands
    {
        bool TryRequestEquip(string actor, string instance, out string reason, string replacing = null);
        bool TryCancelEquipOrder(string actor, out string reason);
        bool TryUnequip(string actor, string instance, out string reason);
        bool TryAssignPolicy(IReadOnlyList<string> actors,string policy,double minimumCondition,out string reason);
        bool TrySetAlwaysArmed(string actor, bool enabled, out string reason);
    }
    public interface IEquipmentQuery : ICharacterArmament
    {
        bool TryReadWeapon(string actor, out WeaponUseView weapon);
        void CollectWeaponOutcomes(long after, List<WeaponOutcome> output);
        long Revision { get; }
        IReadOnlyList<EquipmentDefinition> Definitions { get; }
        IReadOnlyList<EquippedItemView> ReadLoadout(string actor);
        EquipDecision EvaluateEquip(string actor, string instance, string replacing = null);
        bool TryReadTask(string actor, out EquipmentTask task);
        double ReadWarmth(string actor);
        IReadOnlyList<EquipmentPolicyDefinition> Policies { get; }
        EquipmentPolicyAssignment ReadPolicy(string actor);
        bool IsAlwaysArmed(string actor);
    }
    public interface IEquipmentWork
    {
        bool HasWork(string actor);
        bool TryBeginWork(string actor,out string reason);
        void FailWork(string actor,string reason);
        bool TryReadTask(string actor, out EquipmentTask task);
        bool Collect(long task, string actor, double capacityFactor, out string reason);
        bool AdvanceWear(long task, string actor, double seconds, out bool completed, out string reason);
    }
    [Serializable] public sealed class SavedEquipmentBinding { public string slot, kind; public double minimumFunction; }
    [Serializable] public sealed class SavedEquippedItem { public string actor, instance; public SavedEquipmentBinding[] bindings; }
    [Serializable] public sealed class SavedEquipmentWork
    {
        public long id;
        public string actor, instance, replacing;
        public string[] replacements;
        public bool automatic, combatSwitch, selectionOnly;
        public double elapsed;
        public SavedEquipmentBinding[] bindings;
    }
    [Serializable] public sealed class SavedWeaponSelection
    {
        public string actor, instance;
        public double holdRemaining;
    }
    [Serializable] public sealed class EquipmentCheckpoint
    {
        public long sequence, weaponSequence;
        public SavedGuardFacing[] guardFacing=Array.Empty<SavedGuardFacing>();
        public SavedWeaponUse[] weapons = Array.Empty<SavedWeaponUse>();
        public SavedEquippedItem[] equipped = Array.Empty<SavedEquippedItem>();
        public SavedEquipmentWork[] work = Array.Empty<SavedEquipmentWork>();
        public SavedWeaponSelection[] weaponSelections = Array.Empty<SavedWeaponSelection>();
        public SavedEquipmentPolicy[] policies = Array.Empty<SavedEquipmentPolicy>();
        public string[] alwaysArmed = Array.Empty<string>();
        public SavedEquipmentReturn[] returns = Array.Empty<SavedEquipmentReturn>();
    }
}
