using System;
using System.Collections.Generic;
using DungeonStory.World.Campaign;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Campaign/Autonomous Raids")]
    public sealed class AutonomousRaidSO : ScriptableObject
    {
        [Serializable]
        private sealed class SourceRoster
        {
            [SerializeField] internal RaidSourceSO source;
            [SerializeField] internal RaidRosterSO roster;
        }

        [SerializeField] private ScoutRaidObjectiveSO scoutObjective;
        [SerializeField, Min(.000001f)] private double searchRate = .00018;
        [SerializeField, Range(0, 1)] private double rumorPerVisit = .08;
        [SerializeField, Min(.01f)] private double informationLifetime = 5400;
        [SerializeField, Min(.01f)] private double decisionInterval = 10;
        [SerializeField, Min(.01f)] private double returnGrace = 360;
        [SerializeField, Min(.000001f)] private double initiative = 1;
        [Tooltip("Optional roster replacements for this campaign only. Shared raid sources remain unchanged.")]
        [SerializeField] private SourceRoster[] sourceRosters = Array.Empty<SourceRoster>();

        internal AutonomousRaidDefinition Compile(Predicate<string> knownObjective)
        {
            if (!scoutObjective || !knownObjective(scoutObjective.Id))
                throw new ArgumentException("Missing or unregistered scout objective on " + name);
            return new AutonomousRaidDefinition(scoutObjective.Id, searchRate, rumorPerVisit,
                informationLifetime, decisionInterval, returnGrace, initiative);
        }

        internal Dictionary<RaidSourceSO, RaidRosterSO> CompileRosterOverrides(IReadOnlyList<RaidSourceSO> sources)
        {
            if (sourceRosters == null) throw new ArgumentException("Missing autonomous source roster list on " + name);
            var registered = new HashSet<RaidSourceSO>();
            foreach (var source in sources) registered.Add(source);
            var result = new Dictionary<RaidSourceSO, RaidRosterSO>();
            for (int i = 0; i < sourceRosters.Length; i++)
            {
                var row = sourceRosters[i];
                if (row == null || !row.source || !row.roster || !registered.Contains(row.source))
                    throw new ArgumentException("Missing or foreign autonomous source/roster at " + i + " on " + name);
                if (result.ContainsKey(row.source))
                    throw new ArgumentException("Repeated autonomous source roster for " + row.source.name + " on " + name);
                result.Add(row.source, row.roster);
            }
            return result;
        }
    }
}
