using System;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.Serialization;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Need")]
    public sealed class ResidentNeedSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private bool hideInNeeds;
        public bool ShowInNeeds => !hideInNeeds;
        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public string Id => WorldContentKey.Require(id, name);
    }

    // The same need can have a different baseline and progression in each population.
    [Serializable]
    internal sealed class ResidentNeedProfile : ISerializationCallbackReceiver
    {
        [SerializeField] private ResidentNeedSO definition;
        [Tooltip("Optional multiplier for this need's satisfaction drain.")]
        [SerializeField] private PerformanceReferenceSO progressionPerformance;
        [SerializeField] private float minimum, maximum = 1;
        [FormerlySerializedAs("initial"), SerializeField] private float initialSatisfaction;
        [Tooltip("Satisfaction spent per second, whether resting or working.")]
        [SerializeField] private float perSecond;
        [Tooltip("Additional satisfaction spent per working second.")]
        [SerializeField] private float workPerSecond;
        [Tooltip("Minimum satisfaction fraction that grants the comfort bonus.")]
        [FormerlySerializedAs("comfortableThrough"), SerializeField, Range(0, 1)] private float comfortAtOrAbove;
        [SerializeField, Range(0, 1)] private float comfortMood;
        [SerializeField, HideInInspector] private bool satisfactionValues;

        void ISerializationCallbackReceiver.OnBeforeSerialize() => satisfactionValues = true;
        void ISerializationCallbackReceiver.OnAfterDeserialize()
        {
            if (satisfactionValues) return;
            initialSatisfaction = (float)((double)minimum + ((double)maximum - initialSatisfaction));
            comfortAtOrAbove = 1 - comfortAtOrAbove;
            satisfactionValues = true;
        }

        internal ResidentNeedSO Definition => definition;
        internal ResidentNeedRange Compile(Predicate<PerformanceReferenceSO> registered) =>
            new ResidentNeedRange(definition.Id, minimum, maximum, initialSatisfaction, perSecond, workPerSecond, comfortAtOrAbove, comfortMood,
                ResidentRoutineSO.BindPerformance(progressionPerformance, registered, definition.name));
    }
}
