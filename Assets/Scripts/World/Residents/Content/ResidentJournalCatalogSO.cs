using System;
using System.Collections.Generic;
using DungeonStory.World.Residents;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Journal/Catalog")]
    public sealed class ResidentJournalCatalogSO : ScriptableObject
    {
        [SerializeField] private ResidentJournalEventSO pairedPlay, facilityUse, distressStarted, distressRecovered, plunder;
        [SerializeField] private ResidentJournalEventSO checkoutCompleted;
        [SerializeField] private ResidentJournalEventSO replenishmentCompleted;
        [SerializeField] private ResidentJournalEventSO harvestCompleted, shipmentDelivered;
        [SerializeField] private ResidentJournalEventSO traitChanged;
        [SerializeField] private ResidentJournalEventSO recruited;
        [SerializeField] private ResidentJournalEventSO admissionHistory, healthHistory, expedition;
        [SerializeField] private ResidentJournalEventSO equipmentChanged;
        [Tooltip("Keep events used by older saves here after removing their producing action.")]
        [SerializeField] private ResidentJournalEventSO[] registeredEvents = Array.Empty<ResidentJournalEventSO>();
        // Retain custom bindings from catalogs created before consumption events were authored on actions.
        [SerializeField, HideInInspector] private ResidentJournalEventSO meal, drink;
        [SerializeField] private ResidentRumorTopicSO[] topics = Array.Empty<ResidentRumorTopicSO>();
        [SerializeField, Min(1)] private int memoryLimit = 24, importantLimit = 12;

        internal ResidentJournalRules Compile(Dictionary<ResidentJournalEventSO, JournalKind> events)
        {
            if (meal) meal.BindTo(events);
            if (drink) drink.BindTo(events);
            if (registeredEvents == null) throw new ArgumentException($"Missing registered event list on journal {name}.");
            for (int i = 0; i < registeredEvents.Length; i++)
                Bind(registeredEvents[i], $"{nameof(registeredEvents)}[{i}]");
            var playKind = Bind(pairedPlay, nameof(pairedPlay));
            var facilityKind = Bind(facilityUse, nameof(facilityUse));
            var startKind = Bind(distressStarted, nameof(distressStarted));
            var recoveryKind = Bind(distressRecovered, nameof(distressRecovered));
            var plunderKind = Bind(plunder, nameof(plunder));
            var checkoutKind = checkoutCompleted ? Bind(checkoutCompleted, nameof(checkoutCompleted)) : null;
            var replenishmentKind = replenishmentCompleted ? Bind(replenishmentCompleted, nameof(replenishmentCompleted)) : null;
            var traitKind = traitChanged ? Bind(traitChanged, nameof(traitChanged)) : null;
            var recruitedKind = recruited ? Bind(recruited, nameof(recruited)) : null;
            var admissionKind = admissionHistory ? Bind(admissionHistory, nameof(admissionHistory)) : null;
            var harvestKind = harvestCompleted ? Bind(harvestCompleted, nameof(harvestCompleted)) : null;
            var healthKind = healthHistory ? Bind(healthHistory, nameof(healthHistory)) : null;
            var shipmentKind = shipmentDelivered ? Bind(shipmentDelivered, nameof(shipmentDelivered)) : null;
            var expeditionKind = expedition ? Bind(expedition, nameof(expedition)) : null;
            var equipmentKind = equipmentChanged ? Bind(equipmentChanged, nameof(equipmentChanged)) : null;
            if (topics == null) throw new ArgumentException($"Missing rumor topic list on journal {name}.");
            var rules = new RumorRule[topics.Length];
            for (int i = 0; i < topics.Length; i++)
            {
                if (!topics[i]) throw new ArgumentException($"Missing rumor topic on journal {name} at index {i}.");
                rules[i] = topics[i].Compile(events);
            }
            return new ResidentJournalRules(events.Values, playKind, facilityKind, startKind, recoveryKind, plunderKind,
                rules, memoryLimit, importantLimit, checkoutKind, replenishmentKind, traitKind, recruitedKind,
                admissionKind, harvestKind, healthKind, shipmentKind, expeditionKind, equipmentKind);

            JournalKind Bind(ResidentJournalEventSO definition, string field)
            {
                if (!definition) throw new ArgumentException($"Missing event for {field} on journal {name}.");
                return definition.BindTo(events);
            }
        }
    }
}
