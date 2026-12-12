using System;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Actions/Use Facility")]
    public sealed class ResidentFacilityUseSO : ResidentExecutorSO
    {
        public override ResidentActivityKind? ObservedKind => ResidentActivityKind.FacilityUse;
        [SerializeField] private WorldTagSO facilityTag, supplyTag;
        [SerializeField] private ResidentNeedSO need;
        [SerializeField] private HygieneUse hygieneUse;
        [SerializeField] private bool hasHygieneContact;
        [SerializeField] private HygieneContact hygieneContact;
        [Tooltip("Uses a sleeping place assigned to this resident and counts actual sleep.")]
        [SerializeField] private bool usesSleepingPlace;
        [Tooltip("Optional multiplier for need relief during actual use of the facility.")]
        [SerializeField] private PerformanceReferenceSO reliefPerformance;
        [SerializeField, Min(.01f)] private float seconds = 5;
        [Tooltip("Maximum one-way route cost in standard walking seconds, including route penalties. Zero allows any reachable facility.")]
        [SerializeField, Min(0)] private float maximumTravelSeconds;
        [SerializeField, Range(0, 1)] private float relief = .5f;

        [Tooltip("Optional inferior care after the normal service fails. Runs only below the authored satisfaction threshold.")]
        [SerializeField] private bool emergencyAlternative;
        [SerializeField] private ResidentPrimitiveCareKind emergencyKind;
        [SerializeField, Range(0, 1)] private float emergencyBelow = .2f;
        [SerializeField, Min(.01f)] private float emergencySeconds = 6;
        [SerializeField, Range(.01f, 1)] private float emergencyRelief = .5f;
        [SerializeField] private WorldItemSO emergencyResource;
        [SerializeField, Min(1)] private int emergencyUnits = 1;
        [SerializeField] private ResidentNeedSO hygiene;
        [SerializeField, Range(0, 1)] private float hygieneCost;
        [SerializeField, Range(.001f, 1)] private float moodCost = .02f;
        [SerializeField, Min(.01f)] private float moodSeconds = 120;
        [SerializeField] private string discomfortLabel = "Emergency care discomfort";

        internal override ResidentExecutor Compile(ResidentActionContent content)
        {
            int slot = -1;
            if (!float.IsFinite(maximumTravelSeconds) || maximumTravelSeconds < 0)
                throw new ArgumentException($"Invalid maximum travel time on {name}.");
            if (!facilityTag || !content.HasTag(facilityTag) || (supplyTag && !content.HasTag(supplyTag)) ||
                (hygieneUse == HygieneUse.None && (!need || !content.NeedSlots.TryGetValue(need, out slot))) ||
                !(seconds > 0 && float.IsFinite(seconds)) || !(relief > 0 && relief <= 1))
                throw new ArgumentException($"Invalid facility use on {name}.");
            PrimitiveCarePolicy primitive = null;
            if (emergencyAlternative)
            {
                if (!(emergencySeconds > 0 && float.IsFinite(emergencySeconds)) ||
                    !(emergencyRelief > 0 && emergencyRelief <= 1) || !(emergencyBelow >= 0 && emergencyBelow <= 1) ||
                    emergencyUnits <= 0 || emergencyResource && !content.HasItem(emergencyResource) ||
                    !Enum.IsDefined(typeof(ResidentPrimitiveCareKind), emergencyKind) ||
                    emergencyKind == ResidentPrimitiveCareKind.RoughWash && !emergencyResource ||
                    emergencyKind == ResidentPrimitiveCareKind.GroundRest && !usesSleepingPlace ||
                    hygieneCost > 0 && (!hygiene || !content.NeedSlots.ContainsKey(hygiene)))
                    throw new ArgumentException($"Invalid emergency care on {name}.");
                primitive = new PrimitiveCarePolicy(emergencyKind, slot, emergencyBelow, emergencySeconds, emergencyRelief,
                    emergencyResource ? emergencyResource.Id : null, emergencyUnits,
                    hygiene ? content.NeedSlots[hygiene] : -1, hygieneCost,
                    new MoodEffectDefinition("primitive:" + emergencyKind, -moodCost, moodSeconds, discomfortLabel));
            }
            return new ResidentFacilityUseExecutor(new ResidentServiceRequest(facilityTag.Key, supplyTag ? supplyTag.Key : null, usesSleepingPlace),
                slot, seconds, relief, ResidentRoutineSO.BindPerformance(reliefPerformance, content.HasPerformance, name), primitive,
                hygieneUse, hasHygieneContact ? hygieneContact : null, maximumTravelSeconds);
        }
    }
}
