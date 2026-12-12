using System;
using DungeonStory.World.Content;
using DungeonStory.World.Quests.Integration;
using UnityEngine;
namespace DungeonStory.World.Customs
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Customs/Dining practice")]
    public sealed class DiningCustomSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string label, narration;
        [SerializeField] private ResearchProjectSO knowledge;
        [SerializeField] private CustomActivityConditionSO condition;
        [SerializeField] private RoomArrangementSO room;
        [SerializeField, Min(.1f)] private double seconds = 3;
        [SerializeField] private ResidentMoodEffectSO mood;
        internal DiningCustomDefinition Compile(ContentRelations relations, Predicate<ResidentActivitySO> registeredActivity)
        {
            if (!knowledge || !condition || !room || !mood) throw new ArgumentException("Incomplete dining custom: " + name);
            condition.Validate(registeredActivity);
            return new DiningCustomDefinition(WorldContentKey.Require(id, name), label, knowledge.Id, condition.ActivityId,
                room.Compile(relations), seconds, mood.Compile(), narration, condition.Kind);
        }
    }
}
