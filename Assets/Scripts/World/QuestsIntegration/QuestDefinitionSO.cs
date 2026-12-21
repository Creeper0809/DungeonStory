using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEngine;

namespace DungeonStory.World.Quests.Integration
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Quests/Quest")]
    public sealed class QuestDefinitionSO : ScriptableObject
    {
        [Serializable] private sealed class Stage
        {
            [SerializeField] private string key;
            [SerializeField] private QuestStagePolicy policy;
            [SerializeField] private QuestObjectiveSO[] objectives = Array.Empty<QuestObjectiveSO>();
            internal QuestStageDefinition Compile(QuestCompilation context) => new(key, policy,
                Array.ConvertAll(objectives, value => value ? value.Compile(context) : throw new ArgumentException("Missing quest objective.")));
        }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string title;
        [SerializeField, TextArea] private string description;
        [SerializeField] private Sprite referencePicture;
        [SerializeField] private QuestConditionSO offerCondition, acceptCondition, failureCondition;
        [SerializeField] private Stage[] stages = Array.Empty<Stage>();
        [SerializeField] private QuestRewardSO[] rewards = Array.Empty<QuestRewardSO>();
        [SerializeField] private QuestTargetSlotSO[] targetSlots = Array.Empty<QuestTargetSlotSO>();
        public IReadOnlyList<QuestTargetSlotSO> TargetSlots => Array.AsReadOnly(targetSlots);
        [SerializeField] private bool repeatable;
        [SerializeField, Min(0)] private double duration;
        public string Id => WorldContentKey.Require(id, name);
        public string Title => title;
        public string Description => description;
        public Sprite ReferencePicture => referencePicture;
        internal QuestDefinition Compile(QuestCompilation context)
        {
            var slots = new HashSet<QuestTargetSlotSO>(); var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in targetSlots ?? throw new ArgumentException("Missing quest target slots."))
            {
                if (!slot || !slots.Add(slot) || !keys.Add(slot.Key)) throw new ArgumentException("Missing or duplicate quest target slot on " + name);
                _ = slot.Kind;
            }
            var previous = context.RegisteredSlots; context.RegisteredSlots = slots;
            try
            {
                var grants = new List<QuestRewardDefinition>();
                foreach (var reward in rewards)
                {
                    if (!reward) throw new ArgumentException("Missing quest reward.");
                    grants.AddRange(reward.Compile(context));
                }
                return new QuestDefinition(Id, title,
                    Array.ConvertAll(stages, stage => stage?.Compile(context) ?? throw new ArgumentException("Missing quest stage.")),
                    grants,
                    repeatable, duration, offerCondition ? offerCondition.Compile(context) : null,
                    acceptCondition ? acceptCondition.Compile(context) : null, failureCondition ? failureCondition.Compile(context) : null, keys);
            }
            finally { context.RegisteredSlots = previous; }
        }
    }
}
