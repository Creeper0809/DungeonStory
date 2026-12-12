using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Journal/Event")]
    public sealed class ResidentJournalEventSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private bool important;
        [Tooltip("Experience intensity contributed by one occurrence of this event (>= 0). Feeds derived resident power budget.")]
        [SerializeField, Min(0f)] private float experienceIntensity;
        [SerializeField] private ResidentJournalTextSO journalText;

        public double ExperienceIntensity => experienceIntensity;

        internal JournalKind BindTo(Dictionary<ResidentJournalEventSO, JournalKind> events)
        {
            if (events.TryGetValue(this, out var kind)) return kind;
            if (!journalText) throw new ArgumentException($"Missing journal text on event {name}.");
            if (!float.IsFinite(experienceIntensity) || experienceIntensity < 0f)
                throw new ArgumentException($"Invalid experience intensity on event {name}.");
            kind = new JournalKind(WorldContentKey.Require(id, name), important, journalText.Format, experienceIntensity);
            events.Add(this, kind);
            return kind;
        }
    }
}
