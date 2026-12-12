using System;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Actions/Take Automatic Oral Medication")]
    public sealed class ResidentMedicationSO : ResidentExecutorSO
    {
        [SerializeField] private BodyMedicationPolicySO policy;
        [SerializeField] private WorldTagSO itemTag;
        [SerializeField] private WorldTagSO serviceTag;
        [SerializeField] private ResidentJournalEventSO completedEvent;
        internal override DungeonStory.World.Residents.ResidentExecutor Compile(ResidentActionContent content)
        {
            if (!policy || !itemTag || !serviceTag || !content.HasTag(itemTag) || !content.HasTag(serviceTag))
                throw new ArgumentException("Automatic medication requires its policy and registered item/service tags: " + name);
            var kind = completedEvent && content.Events != null ? completedEvent.BindTo(content.Events) : null;
            return new DungeonStory.World.Residents.ResidentConsumeExecutor(policy.Compile(content.HasItem), itemTag.Key, serviceTag.Key, kind);
        }
    }
}
