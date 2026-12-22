using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Relationships;
using DungeonStory.World.Residents;
using UnityEngine;
using UnityEngine.Serialization;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Residents/Routine")]
    public sealed class ResidentRoutineSO : ScriptableObject
    {
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField, Min(.01f)] private float workSeconds = 18, freeSeconds = 12;
        [Tooltip("Automatic production, cultivation and shop work prefer stations within this route cost in standard walking seconds. Distant offers open gradually while idle. Zero disables the preference.")]
        [SerializeField, Min(0)] private float maximumStationTravelSeconds;
        [Tooltip("24 hours, from midnight. Used when a world calendar is present.")]
        [SerializeField] private ResidentScheduleSlot[] dailySchedule = ResidentDaySchedule.DefaultHours();
        [SerializeField] private ResidentNeedProfile[] needs = Array.Empty<ResidentNeedProfile>();
        [SerializeField] private ResidentHygieneProfileSO hygiene;
        public ResidentHygieneProfileSO Hygiene => hygiene;
        public bool ShowInNeeds(string needId)
        {
            foreach (var profile in needs)
                if (profile != null && profile.Definition && profile.Definition.Id == needId) return profile.Definition.ShowInNeeds;
            return true;
        }
        public bool ContainsActivity(ResidentActivitySO activity) => activity && activities != null && Array.IndexOf(activities, activity) >= 0;

        public string NeedDisplayName(string needId)
        {
            foreach (var profile in needs)
                if (profile != null && profile.Definition && profile.Definition.Id == needId) return profile.Definition.DisplayName;
            return needId;
        }
        [Tooltip("Need displayed as meal satisfaction, independently of consumption action order.")]
        [SerializeField] private ResidentNeedSO mealSatisfactionNeed;
        [SerializeField] private ResidentActivitySO[] activities = Array.Empty<ResidentActivitySO>();
        [FormerlySerializedAs("gasEmergencies"), SerializeField] private ResidentHazardSO[] hazards = Array.Empty<ResidentHazardSO>();
        [SerializeField, Range(0, 1)] private float baseMood = .6f;
        [Tooltip("Scales the time a negative mood effect persists for this resident.")]
        [SerializeField] private PerformanceReferenceSO negativeMoodDuration;
        [FormerlySerializedAs("lossOfControlBelow"), SerializeField, Range(0, 1)] private float riskMoodCeiling = .2f;
        [Tooltip("Chance per sustained deprivation event at zero mood. Falls linearly to zero at the mood ceiling.")]
        [SerializeField, Range(0, 1)] private float maxBreakdownChance = .8f;
        [SerializeField] private ResidentDistressSO[] sustainedNeeds = Array.Empty<ResidentDistressSO>();
        [SerializeField] private ResidentJournalCatalogSO journal;
        [SerializeField] private ResidentTraitSO[] traits = Array.Empty<ResidentTraitSO>();
        [Serializable] private struct TraitOption
        {
            public ResidentTraitSO trait;
            [Min(1)] public int weight;
            [Tooltip("같은 그룹에서 이 값이 같은 후보는 하나만 뽑습니다. 성격은 자동으로 같은 축을 제외합니다.")]
            public string exclusiveSet;
        }
        [Serializable] private struct StartingGroup
        {
            [Min(0)] public int noTraitWeight;
            [Tooltip("최대치가 0이면 기존 단일 추첨입니다. 범위를 지정하면 앞에서 뽑은 같은 종류의 성격 또는 일반 특성까지 세어 채웁니다.")]
            [Min(0)] public int minimumTotal, maximumTotal;
            [Tooltip("최소부터 최대까지 각 개수의 추첨 가중치입니다. 비우면 균등하게 뽑습니다."), Min(1)]
            public int[] countWeights;
            public TraitOption[] options;
        }
        [SerializeField] private StartingGroup[] startingTraitGroups = Array.Empty<StartingGroup>();

        [Header("Character role trees")]
        [SerializeField] private CharacterRoleTreeSO residentTree, customerTree, guardTree, invaderTree;
        private CharacterRoleTree[] CompileRoles()
        {
            var assets = new[] { residentTree, customerTree, guardTree, invaderTree };
            return Array.ConvertAll(assets, tree => tree ? tree.Compile() :
                throw new ArgumentException("Missing character role tree on " + name));
        }

        [Serializable] private struct BedsidePreference
        {
            public WorldItemSO item;
            public ResidentPersonalityAxisSO axis;
            [Range(-1, 1)] public float influence;
            [Range(0, 1)] public float minimumInterest;
        }
        [Header("Household sleep")]
        [Tooltip("주민별 고정 취향에 성격의 영향을 더합니다. 기준 이하인 소품은 요청하지 않습니다.")]
        [SerializeField] private BedsidePreference[] bedsidePreferences = Array.Empty<BedsidePreference>();

        private Dictionary<string, (string axis, double influence, double minimum)> CompileBedsidePreferences(Predicate<WorldItemSO> hasItem)
        {
            var rules = new Dictionary<string, (string, double, double)>(StringComparer.Ordinal);
            foreach (var row in bedsidePreferences)
            {
                if (!row.item || (hasItem != null && !hasItem(row.item)) || !row.axis ||
                    !(row.minimumInterest >= 0 && row.minimumInterest <= 1 && row.influence >= -1 && row.influence <= 1) ||
                    !rules.TryAdd(row.item.Id, (row.axis.Id, row.influence, row.minimumInterest)))
                    throw new ArgumentException($"Invalid or duplicate bedside preference on {name}: {row.item?.name}");
            }
            return rules;
        }

        [SerializeField] private ResidentJournalEventSO sharedRestEvent, romanticIncidentEvent;
        [SerializeField, Range(0, 1)] private float affairChancePerNight = .05f, maxAffairChance = .4f, flirtChance = .35f, uncomfortableRestLoss = .08f;
        [SerializeField, Min(0)] private float uncomfortableRestDuration = 120, minimumRomanceAge = 18;
        [SerializeField, Min(0)] private int rejectionLoss = 3, witnessLoss = 5, witnessRadius = 3;
        [SerializeField, Range(0, 1)] private float sharedRestMoodGain = .08f;
        [SerializeField, Min(.1f)] private float sharedRestDuration = 120;
        [SerializeField, Min(.1f)] private float minimumSharedRest = 1;
        [Header("Pregnancy loss")]
        [SerializeField, Range(.01f, 1)] private float pregnancyLossMoodCost = .12f;
        [SerializeField, Min(.1f)] private float pregnancyLossMoodSeconds = 600;
        [Tooltip("연인의 유산에 따른 기분 감소량입니다. X는 친밀도 0, Y는 가구 형성 기준 이상의 점수입니다.")]
        [SerializeField] private Vector2Int datingGriefPoints = new(2, 6);
        [Tooltip("배우자의 유산에 따른 기분 감소량입니다. X는 친밀도 0, Y는 가구 형성 기준 이상의 점수입니다.")]
        [SerializeField] private Vector2Int marriedGriefPoints = new(4, 10);
        [Header("Partnerships")]
        [SerializeField, Min(1)] private int datingAt = 4;
        [SerializeField, Min(1)] private int marriageAt = 8, householdAt = 12;
        [Tooltip("Optional personal journal entries when a couple starts dating, marries or forms a household.")]
        [SerializeField] private ResidentJournalEventSO datingEvent, marriageEvent, householdEvent;
        private string Id => WorldContentKey.Require(id, name);

        public ResidentRoutine Compile(Predicate<WorldTagSO> hasTag, Func<EnvironmentChannelSO, EnvironmentChannelDefinition> findChannel,
            IEnumerable<KeyValuePair<string, ResidentNeedSO>> requiredNeeds, IReadOnlyDictionary<string, ResidentTaskSO> worldTasks = null,
            Predicate<PerformanceReferenceSO> hasPerformance = null, Func<WorkProficiencySO, string> requireProficiency = null, Predicate<WorldItemSO> hasItem = null,
            Predicate<BodyPathogenSO> hasPathogen = null)
        {
            if (hasTag == null) throw new ArgumentNullException(nameof(hasTag));
            if (findChannel == null) throw new ArgumentNullException(nameof(findChannel));
            if (requiredNeeds == null) throw new ArgumentNullException(nameof(requiredNeeds));
            if (activities == null || activities.Length == 0) throw new ArgumentException($"No activities on {name}.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (needs == null) throw new ArgumentException($"Missing need list on {name}.");
            var slots = new Dictionary<ResidentNeedSO, int>();
            var ranges = new ResidentNeedRange[needs.Length];
            for (int i = 0; i < needs.Length; i++)
            {
                var profile = needs[i];
                if (profile == null || !profile.Definition || !slots.TryAdd(profile.Definition, i))
                    throw new ArgumentException($"Missing or repeated need on {name}.");
                ranges[i] = profile.Compile(hasPerformance);
            }
            foreach (var requirement in requiredNeeds)
                if (!requirement.Value || !slots.ContainsKey(requirement.Value))
                    throw new ArgumentException($"Need {requirement.Value?.Id} on burden {requirement.Key} is not registered on routine {name}.");
            if (mealSatisfactionNeed && !slots.ContainsKey(mealSatisfactionNeed))
                throw new ArgumentException($"Meal satisfaction need {mealSatisfactionNeed.Id} is not registered on routine {name}.");
            var events = journal ? new Dictionary<ResidentJournalEventSO, JournalKind>() : null;
            var list = new List<ResidentActivity>(activities.Length);
            var byAsset = new Dictionary<ResidentActivitySO, ResidentActivity>();
            var actionContent = new ResidentActionContent(hasTag, slots, events, hasPerformance, requireProficiency, hasItem);
            foreach (var activity in activities)
            {
                if (activity == null || !ids.Add(activity.Id))
                    throw new ArgumentException($"Missing or duplicate activity on routine {name}.");
                var compiled = activity.Compile(actionContent);
                byAsset.Add(activity, compiled);
                list.Add(compiled);
            }
            if (hazards == null) throw new ArgumentException($"Missing hazard list on {name}.");
            var seen = new HashSet<ResidentHazardSO>();
            var responses = new Dictionary<ResidentEmergencyResponseSO, ResidentActivity>();
            var rules = new ResidentEmergencyRule[hazards.Length];
            for (int i = 0; i < hazards.Length; i++)
            {
                var hazard = hazards[i];
                if (hazard == null || !seen.Add(hazard) || hazard.Response == null)
                    throw new ArgumentException($"Missing hazard, repeated hazard, or missing response at {name}[{i}].");
                if (!responses.TryGetValue(hazard.Response, out var response))
                {
                    response = hazard.Response.Compile();
                    if (!ids.Add(response.Id)) throw new ArgumentException($"Conflicting activity ID {response.Id} on {name}.");
                    responses.Add(hazard.Response, response);
                }
                rules[i] = new ResidentEmergencyRule(hazard.Compile(findChannel), response);
            }
            if (sustainedNeeds == null) throw new ArgumentException($"Missing sustained need list on {name}.");
            var causes = new DistressRule[sustainedNeeds.Length];
            var causeIds = new HashSet<string>(StringComparer.Ordinal);
            var firstUse = new Dictionary<ResidentConsiderationSO, int>();
            for (int i = 0; i < causes.Length; i++)
            {
                if (!sustainedNeeds[i]) throw new ArgumentException($"Missing sustained need on {name}.");
                var signal = sustainedNeeds[i].Signal;
                if (signal.CanShareEvaluation && firstUse.TryGetValue(signal, out int prior))
                    causes[i] = sustainedNeeds[i].Compile(byAsset, causes[prior].Signal, prior, slots);
                else
                {
                    if (signal.CanShareEvaluation) firstUse.Add(signal, i);
                    causes[i] = sustainedNeeds[i].Compile(byAsset, signal.Compile(slots), -1, slots);
                }
                if (!causeIds.Add(causes[i].Id)) throw new ArgumentException($"Duplicate mood cause {causes[i].Id}.");
            }
            var taskSlots = new Dictionary<string, int>(StringComparer.Ordinal);
            var taskDefinitions = new Dictionary<string, ResidentTaskSO>(StringComparer.Ordinal);
            int BindTask(ResidentTaskSO task)
            {
                string key = task.Id;
                if (worldTasks != null && worldTasks.TryGetValue(key, out var worldTask) && worldTask != task)
                    throw new ArgumentException($"Trait on '{name}' uses '{task.name}' but '{worldTask.name}' already defines task '{key}'.");
                if (taskDefinitions.TryGetValue(key, out var existing) && existing != task)
                    throw new ArgumentException($"Trait on '{name}' uses '{task.name}' but '{existing.name}' already defines task '{key}'.");
                if (!taskSlots.TryGetValue(key, out int index))
                {
                    index = taskSlots.Count;
                    taskSlots.Add(key, index);
                    taskDefinitions.Add(key, task);
                }
                return index;
            }
            var registeredTraits = new HashSet<ResidentTraitSO>();
            foreach (var trait in traits ?? Array.Empty<ResidentTraitSO>())
            {
                if (!trait) throw new ArgumentException($"Missing trait on routine {name}.");
                registeredTraits.Add(trait);
            }
            var traitContext = new ResidentTraitCompileContext(slots, BindTask, hasPerformance, findChannel, registeredTraits.Contains);
            var residentTraits = Array.ConvertAll(traits ?? Array.Empty<ResidentTraitSO>(), trait => trait.Compile(in traitContext));
            var partnerships = new PartnershipRules(datingAt, marriageAt, householdAt);
            JournalKind Milestone(ResidentJournalEventSO entry) => events != null && entry ? entry.BindTo(events) : null;
            var sharedRest = Milestone(sharedRestEvent);
            var incident = Milestone(romanticIncidentEvent);
            var romance = new CourtshipRules(affairChancePerNight, maxAffairChance, flirtChance, uncomfortableRestLoss, uncomfortableRestDuration, minimumRomanceAge, rejectionLoss, witnessLoss, witnessRadius);
            var milestones = (Milestone(datingEvent), Milestone(marriageEvent), Milestone(householdEvent));
            if (!(pregnancyLossMoodCost > 0)) throw new ArgumentException("Invalid pregnancy loss mood cost on " + name);
            var pregnancyLoss = new PregnancyLossEffects(
                new MoodEffectDefinition("pregnancy-loss", -pregnancyLossMoodCost, pregnancyLossMoodSeconds, "유산 후 슬픔"),
                (datingGriefPoints.x, datingGriefPoints.y), (marriedGriefPoints.x, marriedGriefPoints.y), householdAt);
            return new ResidentRoutine(Id, workSeconds, freeSeconds, ranges, list, rules, causes, baseMood, riskMoodCeiling,
                maxBreakdownChance, journal ? journal.Compile(events) : null, residentTraits, taskSlots,
                BindPerformance(negativeMoodDuration, hasPerformance, name), partnerships, milestones, sharedRestMoodGain, sharedRestDuration, minimumSharedRest, sharedRest, incident, romance, CompileStartingGroups(residentTraits), CompileRoles(), mealSatisfactionNeed ? mealSatisfactionNeed.Id : null,
                pregnancyLoss, dailySchedule, hygiene ? hygiene.Compile(hasItem, hasPathogen) : null, maximumStationTravelSeconds,
                CompileBedsidePreferences(hasItem));
        }

        private StartingTraitGroup[] CompileStartingGroups(ResidentTraitDefinition[] definitions)
        {
            var registered = new Dictionary<ResidentTraitSO, ResidentTraitDefinition>();
            for (int i = 0; i < definitions.Length; i++) registered.Add(traits[i], definitions[i]);
            var assigned = new HashSet<ResidentTraitSO>();
            return Array.ConvertAll(startingTraitGroups ?? Array.Empty<StartingGroup>(), group =>
            {
                if (group.noTraitWeight < 0 || group.options == null || group.options.Length == 0)
                    throw new ArgumentException("Invalid starting trait group on " + name);
                var options = Array.ConvertAll(group.options, option =>
                {
                    if (!option.trait || !registered.TryGetValue(option.trait, out var trait) ||
                        option.weight <= 0 || !assigned.Add(option.trait))
                        throw new ArgumentException("Missing, unregistered or repeated starting trait on " + name);
                    return (trait, option.weight, option.exclusiveSet);
                });
                return new StartingTraitGroup(group.noTraitWeight, options, group.minimumTotal, group.maximumTotal, group.countWeights, name);
            });
        }

        internal static string BindPerformance(PerformanceReferenceSO formula, Predicate<PerformanceReferenceSO> registered, string owner)
        {
            if (!formula) return null;
            if (registered == null || !registered(formula))
                throw new ArgumentException($"Unregistered performance formula '{formula.Id}' on '{owner}'.");
            return formula.Id;
        }
    }
}
