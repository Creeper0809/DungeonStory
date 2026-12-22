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
        [Tooltip("임신 소식과 친부 소식은 별도 사건으로 등록합니다. 목격자는 당사자만 지정하세요.")]
        [SerializeField] private ResidentRumorTopicSO pregnancyNews, parentageNews;
        [SerializeField] private FamilyDiscretionSettings discretion = new();
        [SerializeField, Min(1)] private int memoryLimit = 24, importantLimit = 12;

        [Serializable]
        private sealed class FamilyDiscretionSettings
        {
            [Tooltip("약한 신뢰와 강한 신뢰에 필요한 친밀도입니다. 이후 두 사람 사이의 비밀 유지 경험을 반영합니다.")]
            [SerializeField, Min(1)] private int weakTrustAt = 1, strongTrustAt = 4;
            [Tooltip("고민 상담과 전언에 필요한 최소 신뢰도입니다.")]
            [SerializeField, Range(1, 2)] private int friendTrust = 2;
            [Tooltip("대담함, 온화함, 사교성의 절댓값이 이 수치 이상이면 해당 동기를 한 단계 조정합니다.")]
            [SerializeField, Range(.01f, 1f)] private float personalityThreshold = .25f;
            [Tooltip("사생활 침해와 관계 손상의 기본 부담입니다.")]
            [SerializeField, Range(0, 2)] private int privacyCost = 1, relationshipCost = 1;
            [Tooltip("제삼자에게 전언하거나 배우자에게 친부 이름을 밝힐 때 각각 감수하는 추가 부담입니다.")]
            [SerializeField, Range(0, 2)] private int relayCost = 2, namingCost = 2;

            internal FamilyDiscretionRules Compile() => new FamilyDiscretionRules(weakTrustAt, strongTrustAt,
                friendTrust, personalityThreshold, privacyCost, relationshipCost, relayCost, namingCost);
        }

        internal ResidentJournalRules Compile(Dictionary<ResidentJournalEventSO, JournalKind> events)
        {
            if (discretion == null) throw new ArgumentException($"Missing family discretion settings on journal {name}.");
            if (meal) meal.BindTo(events);
            if (drink) drink.BindTo(events);
            if (registeredEvents == null) throw new ArgumentException($"Missing registered event list on journal {name}.");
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
            var actionEvents = pregnancyNews || parentageNews ? new HashSet<JournalKind>(events.Values) : null;
            for (int i = 0; i < registeredEvents.Length; i++)
                Bind(registeredEvents[i], $"{nameof(registeredEvents)}[{i}]");
            if (topics == null) throw new ArgumentException($"Missing rumor topic list on journal {name}.");
            var rules = new RumorRule[topics.Length];
            for (int i = 0; i < topics.Length; i++)
            {
                if (!topics[i]) throw new ArgumentException($"Missing rumor topic on journal {name} at index {i}.");
                rules[i] = topics[i].Compile(events);
            }
            return new ResidentJournalRules(events.Values, playKind, facilityKind, startKind, recoveryKind, plunderKind,
                rules, memoryLimit, importantLimit, checkoutKind, replenishmentKind, discretion.Compile(), traitKind, recruitedKind,
                admissionKind, harvestKind, healthKind, shipmentKind, expeditionKind, equipmentKind,
                PrivateNews(pregnancyNews), PrivateNews(parentageNews));

            RumorRule PrivateNews(ResidentRumorTopicSO definition)
            {
                if (!definition) return null;
                var rule = definition.Compile(events);
                if (rule.IncludeLocalWitnesses || actionEvents.Contains(rule.Source))
                    throw new ArgumentException($"Family topic {rule.TopicId} needs a dedicated event with participants only on {name}.");
                return rule;
            }

            JournalKind Bind(ResidentJournalEventSO definition, string field)
            {
                if (!definition) throw new ArgumentException($"Missing event for {field} on journal {name}.");
                return definition.BindTo(events);
            }
        }
    }
}
