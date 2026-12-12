using System;

namespace DungeonStory.World.Persistence
{
    [Serializable] public sealed class DefenseCheckpoint
    {
        public long lastRaidPlanId;
        public int entered, escaped, defeated, recruited, captured, shots, hits;
        public int coreStrikes, destroyedCores, lootTaken, lootEscaped, lootDropped, lootConsumed;
        public SavedInvader[] invaders;
        public SavedTowerCooldown[] cooldowns;
        public SavedTrapTuning[] tuning;
        public SavedRaidLoot[] pendingLoot;
        public SavedRaidSchedule[] raidSchedule;
        public SavedRaidReceipt[] raidReceipts;
    }
    [Serializable] public sealed class SavedTrapTuning
    {
        public string site, frame;
        public SavedTrapLoadout desired, applied;
        public bool armed, pending, hasApplied;
        public double cooldown;
    }
    [Serializable] public sealed class SavedTrapLoadout
    {
        public SavedTrapSlot[] slots;
        public int area, trigger, target, eligibility;
    }
    [Serializable] public sealed class SavedTrapSlot
    {
        public string slot, payload;
        public int units;
    }
    [Serializable] public sealed class SavedRaidSchedule
    {
        public long planId;
        public string source;
        public long sequence;
        public double preparationRemaining;
        public string objective, target, kind;
        public SavedCell entry;
        public int planned, remaining;
        public double interval, untilNext;
        public bool targetRemoved, entryBlocked;
        public bool dispatched, localAdmissionStarted;
        public string travellingParty, travelProblem;
        public int withdrawn;
        public SavedRaidRosterEntry[] roster;
        public SavedRaidProvision[] provisions;
        public SavedRaidMember[] members;
    }
    [Serializable] public sealed class SavedRaidLoot
    {
        public SavedCell cell;
        public string item;
        public int units;
        public Inventory.SavedStockLot[] food;
    }
    [Serializable] public sealed class SavedInvader
    {
        public DungeonStory.World.Industry.SavedRaidRisk[] risks=Array.Empty<DungeonStory.World.Industry.SavedRaidRisk>();
        public string captive;
        public bool carryingCaptive;
        public DungeonStory.World.Navigation.SavedForcedMotion motion;
        public int id;
        public long planId;
        public int hp; // Read only for checkpoints before v58.
        public string kind, characterId;
        public SavedCell cell, goal, entry;
        public string objective, target;
        public string aggressor;
        public int activity, cargo;
        public Inventory.SavedStockLot[] food;
        public double workSeconds;
        public double arrivalOffset;
    }
    [Serializable] public sealed class SavedTowerCooldown
    {
        public string site;
        public double seconds;
    }
    [Serializable] public sealed class SavedRaidProvision
    { public string kind,item; public int unitsPerMember; }
    [Serializable] public sealed class SavedRaidRosterEntry
    { public string kind, recruitment; public int count; }
    [Serializable] public sealed class SavedRaidMember
    { public string character, kind; }
    [Serializable] public sealed class SavedRaidReceipt
    {
        public string source,objective,kind;
        public long sequence,planId;
        public SavedCell entry;
        public int count;
        public double preparation,interval;
        public SavedRaidRosterEntry[] roster;
        public SavedRaidProvision[] provisions;
    }
}
