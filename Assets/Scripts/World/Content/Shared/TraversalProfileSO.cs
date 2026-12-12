using System;
using System.Collections.Generic;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Traversal Profile")]
    public sealed class TraversalProfileSO : ScriptableObject
    {
        [Serializable] private struct EnvironmentRule
        {
            public EnvironmentChannelSO channel;
            public bool hasMinimum, hasMaximum;
            public float minimum, maximum;
            public bool forbidOutside;
            [Min(0)] public int costPerUnitOutside;
        }

        [SerializeField] private bool canOpenDoors = true, canSwim;
        [SerializeField, Min(1)] private int standingHeightCells = 2;
        [SerializeField, Range(.1f,.8f)] private float swimmingBodyDepth = .55f;
        [SerializeField] private TraversalKind allowedKinds = TraversalKind.All;
        [SerializeField, Min(1)] private int walkCost = 100;
        [SerializeField, Min(0)] private int doorCost = 200;
        [SerializeField] private bool canStepLedges = true;
        [SerializeField, Min(0)] private float minimumLedgeWalking = .5f;
        [SerializeField] private DoorAccessSO[] grants = Array.Empty<DoorAccessSO>();
        [SerializeField] private EnvironmentRule[] environment = Array.Empty<EnvironmentRule>();

        public TraversalPolicy CreatePolicy(EnvironmentSimulation simulation)
        {
            uint access = 0;
            foreach (var grant in grants)
            {
                if (grant == null) throw new ArgumentException($"Missing access grant on {name}.");
                access |= grant.RequiredAccess;
            }
            var costs = new List<TraversalCostBand>();
            var limits = new List<TraversalLimit>();
            foreach (var rule in environment)
            {
                if (rule.channel == null || !rule.hasMinimum && !rule.hasMaximum ||
                    rule.costPerUnitOutside < 0 || !rule.forbidOutside && rule.costPerUnitOutside == 0 ||
                    rule.hasMinimum && !float.IsFinite(rule.minimum) || rule.hasMaximum && !float.IsFinite(rule.maximum))
                    throw new ArgumentException($"Invalid environmental movement rule on {name}.");
                string channel = rule.channel.Id;
                float minimum = rule.hasMinimum ? rule.minimum : float.NegativeInfinity;
                float maximum = rule.hasMaximum ? rule.maximum : float.PositiveInfinity;
                if (rule.forbidOutside) limits.Add(new TraversalLimit(channel, minimum, maximum));
                if (rule.costPerUnitOutside > 0) costs.Add(new TraversalCostBand(channel, minimum, maximum, rule.costPerUnitOutside));
            }
            var policy = new TraversalPolicy(canOpenDoors, canSwim, allowedKinds, access, walkCost, doorCost,
                environmentCosts: costs, environmentLimits: limits,
                canStepLedges: canStepLedges, minimumLedgeWalking: minimumLedgeWalking, swimmingBodyDepth: swimmingBodyDepth, standingHeightCells: standingHeightCells);
            if (!policy.CanBind(simulation, out string error)) throw new ArgumentException(name + ": " + error);
            return policy;
        }
    }
}
