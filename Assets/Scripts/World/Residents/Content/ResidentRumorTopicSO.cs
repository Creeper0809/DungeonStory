using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Journal/Rumor Topic")]
    public sealed class ResidentRumorTopicSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private ResidentJournalEventSO source;
        [SerializeField] private ResidentWitnessRuleSO witnesses;
        [SerializeField] private ResidentRelayRuleSO relay;
        [SerializeField] private ResidentJournalTextSO claimText;
        [Tooltip("Share of the source event's experience intensity granted to direct eyewitnesses (Hops == 0). Hearsay (Hops > 0) never grants intensity.")]
        [SerializeField, Range(0f, 1f)] private float witnessIntensityScale;

        [Tooltip("EmojiOne character displayed above residents while discussing this topic.")]
        [SerializeField] private string emoticon = "☺";

        internal RumorRule Compile(Dictionary<ResidentJournalEventSO, JournalKind> events)
        {
            if (!source || !events.TryGetValue(source, out var kind))
                throw new ArgumentException($"Rumor topic {name} needs a source event bound on its journal.");
            if (!witnesses) throw new ArgumentException($"Missing witness rule on rumor topic {name}.");
            if (!relay) throw new ArgumentException($"Missing relay rule on rumor topic {name}.");
            if (!claimText) throw new ArgumentException($"Missing claim text on rumor topic {name}.");
            if (!float.IsFinite(witnessIntensityScale) || witnessIntensityScale < 0f || witnessIntensityScale > 1f)
                throw new ArgumentException($"Invalid witness intensity scale on rumor topic {name}.");
            return new RumorRule(WorldContentKey.Require(id, name), kind, witnesses.IncludeLocalWitnesses, witnesses.WitnessRadius,
                relay.LifetimeSeconds, relay.MaxHops, relay.SelectionWeight, claimText.Format, emoticon, witnessIntensityScale);
        }
    }
}
