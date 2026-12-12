using System;
using System.Collections.Generic;
using UnityEngine;
using DungeonStory.World.Residents;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName="DungeonStory/World/Residents/Breakdown Episode")]
    public sealed class ResidentBreakdownSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private ResidentBreakdownKind kind;
        [SerializeField, HideInInspector] private ResidentBreakdownKind followup;
        [SerializeField] private ResidentBreakdownSO followupDefinition;
        [SerializeField] private ResidentActivitySO recoveryActivity, aftercareActivity;
        [SerializeField] private ResidentNeedSO need, hygiene;
        [SerializeField] private WorldTagSO foodTag;
        [SerializeField] private WorldItemSO naturalWater;
        [SerializeField] private WorldItemSO cleanupItem;
        [SerializeField] private int cleanMassPerItem=8;
        [SerializeField, Range(0,1)] private float witnessMoodLoss=.04f;
        [SerializeField] private float settleSeconds=30, checkSeconds=2, actionSeconds=6, useMultiplier=1, recoveryTarget=.9f, weight=1;
        [SerializeField] private float moodGain=.1f, moodSeconds=180;
        [Tooltip("Actual nearby resident count used for crowd stimulation and withdrawal; no acoustic simulation.")]
        [SerializeField] private int crowdRadius=3, crowdCount=2;
        [SerializeField] private int wasteUnits=8, cleanUnits=8, affinityGain=5;
        internal ResidentBreakdownDefinition Compile(Dictionary<ResidentActivitySO,ResidentActivity> activities, Dictionary<ResidentNeedSO,int> slots,
            ISet<ResidentBreakdownSO> registered)
        {
            if (followup != ResidentBreakdownKind.None)
                throw new ArgumentException("Migrate the legacy breakdown followup to an explicit definition: " + id + " (" + name + ")");
            if (followupDefinition && (registered == null || !registered.Contains(followupDefinition)))
                throw new ArgumentException("Breakdown followup is not registered in this distress rule: " + id + " (" + name + ") -> " + followupDefinition.id + " (" + followupDefinition.name + ")");
            if (!recoveryActivity || !activities.TryGetValue(recoveryActivity,out var recovery) || !need || !slots.TryGetValue(need,out int slot))
                throw new ArgumentException("Breakdown needs a registered recovery activity and need: "+name);
            ResidentActivity after=null;
            if (aftercareActivity && !activities.TryGetValue(aftercareActivity,out after)) throw new ArgumentException("Unknown breakdown aftercare: "+name);
            int hygieneSlot=-1;
            if (hygiene && !slots.TryGetValue(hygiene,out hygieneSlot)) throw new ArgumentException("Unknown breakdown hygiene need: "+name);
            return new ResidentBreakdownDefinition(WorldContentKey.Require(id,name),string.IsNullOrWhiteSpace(displayName)?name:displayName,
                kind,followupDefinition ? WorldContentKey.Require(followupDefinition.id, followupDefinition.name) : null,recovery,after,slot,hygieneSlot,foodTag?foodTag.Key:null,naturalWater?naturalWater.Id:null,
                settleSeconds,checkSeconds,actionSeconds,useMultiplier,recoveryTarget,weight,moodGain,moodSeconds,
                crowdRadius,crowdCount,wasteUnits,cleanUnits,affinityGain,cleanupItem?cleanupItem.Id:null,cleanMassPerItem,witnessMoodLoss);
        }
    }
}
