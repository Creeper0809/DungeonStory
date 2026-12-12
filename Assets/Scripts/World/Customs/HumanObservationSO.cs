using System;
using DungeonStory.World.Content;
using DungeonStory.World.Quests.Integration;
using UnityEngine;
namespace DungeonStory.World.Customs
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Customs/Meal observation")]
    public sealed class HumanObservationSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label, observerNarration, captiveNarration;
        [SerializeField] private ResearchProjectSO knowledge;
        [SerializeField] private BodyPlanSO bodyPlan;
        [SerializeField] private CustomActivityConditionSO condition;
        [SerializeField] private RoomArrangementSO room;
        [SerializeField] private string actionKey = "observe-meal";
        [SerializeField, Min(.1f)] private double seconds = 4;
        [SerializeField, Min(1)] private int capacity = 3;
        [SerializeField, Min(1)] private int maximumDistance = 3;
        [SerializeField, Min(0)] private double favor = 1;
        [SerializeField] private ResidentMoodEffectSO observerMood, captiveMood;
        public string Id => WorldContentKey.Require(id, name);
        internal ObservationDefinition Compile(ContentRelations relations, Predicate<ResidentActivitySO> registeredActivity)
        {
            if (!knowledge || !bodyPlan || !condition || !room || !observerMood || !captiveMood) throw new ArgumentException("Incomplete meal observation: " + name);
            condition.Validate(registeredActivity);
            return new ObservationDefinition(Id, label, knowledge.Id, bodyPlan.Id, room.Compile(relations),
                actionKey, seconds, capacity, favor, observerMood.Compile(), captiveMood.Compile(), observerNarration, captiveNarration, maximumDistance, condition.ActivityId, condition.Kind);
        }
    }
}
